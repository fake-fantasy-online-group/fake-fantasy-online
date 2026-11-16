using FakeFantasyOnline.Application;

namespace FakeFantasyOnline.Presentation.ReferenceAssets
{
public sealed partial class ReferenceWorldReceiveOwner : ICombatEntityTailReceiveOwner, IEntityDashReceiveOwner
{
    public void ReceiveEntityPath(int id, int[] xs, int[] ys, int speed) =>
        CombatWorld.MovePath(id, xs, ys, speed);

    public void ReceiveCombatResult(int attackerId, int targetId, int damage, int flags, int targetHp) =>
        CombatWorld.OnCombat(attackerId, targetId, damage, flags, targetHp);

    public void ReceiveEntityOwner(int id, int ownerId) => CombatWorld.SetOwner(id, ownerId);

    // 0x8078: same-map skill displacement, interpolated instead of the legacy 0x8018 Snap.
    public void ReceiveEntityDash(int id, int x, int y, int dir, int durationMs) =>
        CombatWorld.DashEntity(id, x, y, durationMs);
}
}
