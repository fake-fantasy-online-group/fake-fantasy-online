namespace FakeFantasyOnline.Presentation.ReferenceAssets
{
/// <summary>
/// Router for 0x8078 SCEntityDash, mirroring <see cref="MovePath"/>'s resolution order: the local
/// player first, then remote players, then monsters. The server has already moved the entity;
/// each owner only interpolates its drawn position over 150-250 ms instead of snapping, which is
/// what keeps same-map skills (charge, lunge, phantom, shadow step, rescue) free of the
/// SwitchMap/TransitionTo reload.
/// </summary>
public partial class CombatWorld
{
    public static long DashRecv;

    public static void DashEntity(int id, int x, int y, int durationMs)
    {
        DashRecv++;
        if (id == NetClient.SelfEntityId)
        {
            if (!ReferenceEquals(PlayerController.I, null)) PlayerController.I.BeginDash(x, y, durationMs);
            return;
        }

        if (!I) return;
        RemotePlayer player;
        if (I.players.TryGetValue(id, out player) && player)
        {
            player.BeginDash(x, y, durationMs);
            return;
        }

        MonsterEntity monster;
        if (I.monsters.TryGetValue(id, out monster) && monster)
        {
            monster.BeginDash(x, y, durationMs);
            return;
        }

        NoteNoTarget(id);
    }
}
}
