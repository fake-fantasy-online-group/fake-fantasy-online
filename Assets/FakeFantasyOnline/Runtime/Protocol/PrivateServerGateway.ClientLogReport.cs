using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FakeFantasyOnline.Application;
using FakeFantasyOnline.Foundation;

namespace FakeFantasyOnline.Protocol
{
/// <summary>
/// /report upload exchange (server/docs/protocol/dash-and-client-log-v1.md): Begin, wait for
/// 0x8077 status 0, chunks in order with offset == bytes already sent, End, final 0x8077.
/// </summary>
/// <remarks>
/// Chunks leave one at a time through the ordinary gateway send gate with a short gap, so an upload
/// never occupies more than one frame of the native 45-frames-per-second transmit budget in a row
/// and combat requests keep interleaving. Results are taken from the host-thread dispatch before
/// any world owner, so a map change cannot strand an upload (the server also admits the three
/// request opcodes during map loading).
/// </remarks>
public sealed partial class PrivateServerGateway : IClientLogReportCommands
{
    private static readonly TimeSpan ClientLogReadyTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan ClientLogStoredTimeout = TimeSpan.FromSeconds(60);
    private const int ClientLogChunkGapMilliseconds = 60;

    private readonly object _clientLogSync = new object();
    private TaskCompletionSource<ClientLogUploadReceipt> _clientLogResult;
    private bool _clientLogBusy;

    public async Task<Result<ClientLogUploadReceipt>> UploadClientLogAsync(
        ClientLogUpload upload, CancellationToken cancellationToken)
    {
        if (upload == null) throw new ArgumentNullException(nameof(upload));
        if (_stage != GatewayStage.InWorld)
            return Result<ClientLogUploadReceipt>.Failure("clientlog.stage", "请进入游戏后再上报日志");

        byte[] begin;
        try
        {
            begin = PrivateServerClientLogCodec.EncodeBegin(upload);
        }
        catch (ArgumentException exception)
        {
            return Result<ClientLogUploadReceipt>.Failure("clientlog.request.invalid", exception.Message);
        }

        lock (_clientLogSync)
        {
            if (_clientLogBusy)
                return Result<ClientLogUploadReceipt>.Failure("clientlog.busy", "上一次日志上报还没有完成");
            _clientLogBusy = true;
        }

        try
        {
            Task<ClientLogUploadReceipt> ready = ArmClientLogResult();
            await SendAsync(ProtocolOpcodes.ClientLogBeginRequest, begin, cancellationToken).ConfigureAwait(false);
            ClientLogUploadReceipt first = await WaitClientLogResult(ready, ClientLogReadyTimeout, cancellationToken)
                .ConfigureAwait(false);
            if (first == null)
                return Result<ClientLogUploadReceipt>.Failure("clientlog.timeout", "服务器没有响应日志上报（服务器可能尚未升级）");
            if (first.Status != ClientLogUploadReceipt.Ready)
                return Result<ClientLogUploadReceipt>.Success(first);

            // Armed before the first chunk: a BadRequest/Expired reply mid-stream stops the loop.
            Task<ClientLogUploadReceipt> final = ArmClientLogResult();
            byte[] data = upload.Compressed;
            for (int offset = 0; offset < data.Length; offset += ClientLogUpload.MaxChunkBytes)
            {
                if (final.IsCompleted) return Result<ClientLogUploadReceipt>.Success(final.Result);
                int count = Math.Min(ClientLogUpload.MaxChunkBytes, data.Length - offset);
                await SendAsync(ProtocolOpcodes.ClientLogChunkRequest,
                        PrivateServerClientLogCodec.EncodeChunk(offset, data, offset, count), cancellationToken)
                    .ConfigureAwait(false);
                await Task.Delay(ClientLogChunkGapMilliseconds, cancellationToken).ConfigureAwait(false);
            }

            if (final.IsCompleted) return Result<ClientLogUploadReceipt>.Success(final.Result);
            await SendAsync(ProtocolOpcodes.ClientLogEndRequest, PrivateServerClientLogCodec.EncodeEnd(),
                cancellationToken).ConfigureAwait(false);
            ClientLogUploadReceipt done = await WaitClientLogResult(final, ClientLogStoredTimeout, cancellationToken)
                .ConfigureAwait(false);
            return done == null
                ? Result<ClientLogUploadReceipt>.Failure("clientlog.timeout", "服务器保存日志超时，请稍后重试")
                : Result<ClientLogUploadReceipt>.Success(done);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (IsWireFailure(exception) || exception is OperationCanceledException)
        {
            return Result<ClientLogUploadReceipt>.Failure("clientlog.send.failure", "日志发送失败：与服务器的连接已断开");
        }
        finally
        {
            lock (_clientLogSync)
            {
                _clientLogResult = null;
                _clientLogBusy = false;
            }
        }
    }

    private Task<ClientLogUploadReceipt> ArmClientLogResult()
    {
        var pending = new TaskCompletionSource<ClientLogUploadReceipt>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_clientLogSync) _clientLogResult = pending;
        return pending.Task;
    }

    private static async Task<ClientLogUploadReceipt> WaitClientLogResult(
        Task<ClientLogUploadReceipt> pending, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using (var timer = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            Task delay = Task.Delay(timeout, timer.Token);
            Task winner = await Task.WhenAny(pending, delay).ConfigureAwait(false);
            timer.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
            return winner == pending ? pending.Result : null;
        }
    }

    /// <summary>Consumes 0x8077 on both dispatch routes; stale results without a waiter are dropped.</summary>
    private bool TryReceiveClientLogPacket(ushort opcode, byte[] payload)
    {
        if (opcode != ProtocolOpcodes.ClientLogResult) return false;
        ClientLogUploadReceipt receipt = PrivateServerClientLogCodec.DecodeResult(payload);
        TaskCompletionSource<ClientLogUploadReceipt> pending;
        lock (_clientLogSync)
        {
            pending = _clientLogResult;
            _clientLogResult = null;
        }
        pending?.TrySetResult(receipt);
        return true;
    }

    /// <summary>
    /// 0x8078 for an owner that cannot interpolate (or no owner yet) becomes the exact legacy
    /// 0x8018 Snap, i.e. the pre-capability behaviour, so the position is never lost.
    /// </summary>
    private bool RewriteEntityDashForOwner(ref ushort opcode, ref byte[] payload)
    {
        if (opcode != ProtocolOpcodes.EntityDash) return false;
        EntityDashState dash = PrivateServerEntityDashCodec.Decode(payload);
        if (_worldReceiveOwner is IEntityDashReceiveOwner owner)
        {
            owner.ReceiveEntityDash(dash.Id, dash.X, dash.Y, dash.Dir, dash.DurationMs);
            // Observers see the authoritative landing point exactly as a Snap would publish it.
            PublishRemotePathState(new WorldRemotePathState(dash.Id, -1,
                new List<WorldPathPoint> { new WorldPathPoint(dash.X, dash.Y) },
                nativeMovementHandled: true), CancellationToken.None);
            return true;
        }

        opcode = ProtocolOpcodes.EntityMovePath;
        payload = PrivateServerEntityDashCodec.ToLegacySnapPath(dash);
        return false;
    }
}
}
