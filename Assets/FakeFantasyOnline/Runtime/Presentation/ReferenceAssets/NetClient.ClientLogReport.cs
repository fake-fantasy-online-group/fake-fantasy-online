using System;
using System.Threading;
using System.Threading.Tasks;
using FakeFantasyOnline.Application;
using FakeFantasyOnline.Foundation;

namespace FakeFantasyOnline.Presentation.ReferenceAssets
{
internal partial class NetClient
{
    // /report upload (0x10a0..0x10a2 / 0x8077). Bound by ReferenceCharacterSkillUsePort to the
    // gateway's IClientLogReportCommands; unbound means this session cannot upload logs.
    private Func<ClientLogUpload, CancellationToken, Task<Result<ClientLogUploadReceipt>>> writeClientLog;

    internal void BindClientLogWriterForIndependentRuntime(
        Func<ClientLogUpload, CancellationToken, Task<Result<ClientLogUploadReceipt>>> writer) =>
        writeClientLog = writer;

    internal bool CanUploadClientLogForIndependentRuntime => writeClientLog != null;

    internal Task<Result<ClientLogUploadReceipt>> UploadClientLogForIndependentRuntime(
        ClientLogUpload upload, CancellationToken cancellationToken) =>
        writeClientLog != null
            ? writeClientLog(upload, cancellationToken)
            : Task.FromResult(Result<ClientLogUploadReceipt>.Failure("clientlog.unsupported", "当前连接不支持日志上报"));
}
}
