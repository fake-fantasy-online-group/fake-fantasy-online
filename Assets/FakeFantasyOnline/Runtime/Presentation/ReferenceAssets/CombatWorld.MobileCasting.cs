using UnityEngine;

namespace FakeFantasyOnline.Presentation.ReferenceAssets
{
public partial class CombatWorld
{
    // Mobile casts are immediate intents. Never create approach/queued intents or change
    // selection/auto-attack: the player's existing movement belongs to the movement owner.
    internal static float MobileSkillRange(int skillId, float fallback)
    {
        if (AuthoritativeProfessionSkill.Uses(skillId))
        {
            var value = AuthoritativeProfessionSkill.Current(skillId);
            // Preserve the negotiated contract's existing nonpositive-distance semantics.
            return value != null && value.CastDistance > 0 ? value.CastDistance : float.PositiveInfinity;
        }
        return fallback > 0 ? fallback : 100f;
    }

    // A direction point is an orientation, not a cast destination. Acquire and
    // revalidate its target against the current footprint, not CastDistance (e.g.
    // multi-throw has Dist 50 but a 500-pixel cone). Aiming at a rectangle's target
    // puts it on the centerline, so length, not the corner search radius, is reach.
    private static float MobileTargetRange(int skillId, float fallback)
    {
        var aim = SkillTargeting.Resolve(skillId, out _, out float radius, out _,
            out float length, out _, out _);
        if (aim == SkillTargeting.Aim.Direction)
            return Mathf.Max(0f, length > 0f ? length : radius);
        return MobileSkillRange(skillId, fallback);
    }

    private static bool MobileReady(int skillId)
    {
        if (PlayerController.I == null) return false;
        if (AuthoritativeProfessionSkill.Uses(skillId) && !AuthoritativeProfessionSkill.LearnedActive(skillId)) return false;
        return true;
    }

    private static bool MobileWithin(Vector2 point, float range)
    {
        var pc = PlayerController.I;
        return pc != null && (point - new Vector2(pc.worldX, pc.worldY)).sqrMagnitude <= range * range;
    }

    private static bool MobileCandidate(int skillId, object source, float range, out int id, out Vector2 point)
    {
        id = 0; point = default;
        if (AuthoritativeProfessionSkill.Current(skillId)?.InputMode == "trapEntity") return false;
        if (source is MonsterEntity monster)
        {
            if (monster == null || !monster.gameObject.activeInHierarchy || monster.hp <= 0 || monster.NoAttack) return false;
            if (AuthoritativeProfessionSkill.Uses(skillId))
            {
                if (AuthoritativeProfessionSkill.ValidateTarget(skillId, monster) != null) return false;
            }
            else
            {
                var info = Win05.SkillInfo(skillId);
                if (info == null || info.canEnemy != 1) return false;
            }
            id = monster.id; point = new Vector2(monster.worldX, monster.worldY);
        }
        else if (source is RemotePlayer remote)
        {
            if (remote == null || !remote.gameObject.activeInHierarchy ||
                (remote.PickBoxForIndependentRuntime != null && !remote.PickBoxForIndependentRuntime.enabled)) return false;
            if (AuthoritativeProfessionSkill.Uses(skillId))
            {
                // Current authority advertises party targets, not hostile-player PvP.
                if (AuthoritativeProfessionSkill.ValidateTarget(skillId, remote) != null) return false;
            }
            else
            {
                var info = Win05.SkillInfo(skillId);
                if (remote.IsDead || info == null) return false;
                bool friendly = SocialClient.InParty(remote.id) || !remote.HostileToLocal;
                if (friendly ? info.canFriendly != 1 : info.canEnemy != 1) return false;
                if (friendly && remote.SupportHostileToLocal && !SocialClient.InParty(remote.id)) return false;
            }
            id = remote.id; point = new Vector2(remote.worldX, remote.worldY);
        }
        else return false;
        return id != 0 && MobileWithin(point, range);
    }

    internal static bool TryMobileSkillTarget(int skillId, float rangePx, bool allowNearest,
        out int targetId, out Vector2 worldPixels)
    {
        targetId = 0; worldPixels = default;
        if (!MobileReady(skillId) || I == null) return false;
        float range = MobileTargetRange(skillId, rangePx);
        object selected = TargetSelect.CurrentSourceForIndependentRuntime;
        if (MobileCandidate(skillId, selected, range, out targetId, out worldPixels)) return true;
        if (selected == null && SocialClient.SelectedMemberId != 0 &&
            I.players.TryGetValue(SocialClient.SelectedMemberId, out var member) &&
            MobileCandidate(skillId, member, range, out targetId, out worldPixels)) return true;
        if (!allowNearest) { targetId = 0; worldPixels = default; return false; }
        var pc = PlayerController.I;
        return MobileNearest(skillId, range, new Vector2(pc.worldX, pc.worldY), float.PositiveInfinity,
            out targetId, out worldPixels);
    }

    private static bool MobileNearest(int skillId, float range, Vector2 origin, float hitRadius,
        out int targetId, out Vector2 point)
    {
        targetId = 0; point = default;
        float best = hitRadius * hitRadius;
        foreach (var monster in I.monsters.Values)
            MobileConsider(skillId, monster, range, origin, ref best, ref targetId, ref point);
        foreach (var player in I.players.Values)
            MobileConsider(skillId, player, range, origin, ref best, ref targetId, ref point);
        return targetId != 0;
    }

    private static void MobileConsider(int skillId, object source, float range, Vector2 origin,
        ref float best, ref int targetId, ref Vector2 point)
    {
        if (!MobileCandidate(skillId, source, range, out int id, out Vector2 candidate)) return;
        float distance = (candidate - origin).sqrMagnitude;
        if (distance < best || (distance == best && (targetId == 0 || id < targetId)))
        { best = distance; targetId = id; point = candidate; }
    }

    internal static bool TryMobileSkillTargetAt(int skillId, int gx, int gy, float rangePx,
        out int targetId, out Vector2 worldPixels)
    {
        targetId = 0; worldPixels = default;
        return MobileReady(skillId) && I != null && MobileNearest(skillId, MobileSkillRange(skillId, rangePx),
            new Vector2(gx, gy), 48f, out targetId, out worldPixels);
    }

    private static bool MobileTargetById(int skillId, int id, float range, out Vector2 point)
    {
        point = default;
        if (I == null) return false;
        if (I.monsters.TryGetValue(id, out var monster) && MobileCandidate(skillId, monster, range, out _, out point)) return true;
        return I.players.TryGetValue(id, out var player) && MobileCandidate(skillId, player, range, out _, out point);
    }

    internal static bool TryMobileUnitCast(int skillId, float rangePx, bool allowNearest)
    {
        if (!MobileReady(skillId) || NetClient.I == null) return false;
        var value = AuthoritativeProfessionSkill.Current(skillId);
        if (value != null && value.InputMode != "entity" && value.InputMode != "self") return false;
        if (value != null && value.InputMode == "self") { NetClient.I.UseSkill(skillId, 0); return true; }
        if (TryMobileSkillTarget(skillId, rangePx, allowNearest, out int id, out _) &&
            MobileTargetById(skillId, id, MobileSkillRange(skillId, rangePx), out _))
        { NetClient.I.UseSkill(skillId, id); return true; }
        bool selfFallback = value != null
            ? value.TargetSelf && value.SelfFallback && !value.DeadTargetOnly
            : Win05.SkillInfo(skillId)?.canSelf == 1;
        if (selfFallback && CharData.hp > 0)
        { NetClient.I.UseSkill(skillId, 0); return true; }
        return false;
    }

    internal static bool TryMobileUnitCastAt(int skillId, int gx, int gy, float rangePx)
    {
        if (!MobileReady(skillId) || NetClient.I == null) return false;
        var value = AuthoritativeProfessionSkill.Current(skillId);
        if (value != null && value.InputMode != "entity") return false;
        bool found = TryMobileSkillTargetAt(skillId, gx, gy, rangePx, out int id, out Vector2 targetPoint);
        var pc = PlayerController.I;
        Vector2 pointer = new Vector2(gx, gy);
        float selfDistance = (pointer - new Vector2(pc.worldX, pc.worldY)).sqrMagnitude;
        bool canSelf = value != null ? value.TargetSelf && !value.DeadTargetOnly : Win05.SkillInfo(skillId)?.canSelf == 1;
        if (canSelf && CharData.hp > 0 && selfDistance <= 48f * 48f && (!found || selfDistance < (pointer - targetPoint).sqrMagnitude))
        { NetClient.I.UseSkill(skillId, 0); return true; }
        if (!found || !MobileTargetById(skillId, id, MobileSkillRange(skillId, rangePx), out _)) return false;
        NetClient.I.UseSkill(skillId, id);
        return true;
    }

    internal static Vector2 ClampMobileGround(int skillId, Vector2 point, float rangePx)
    {
        var pc = PlayerController.I;
        if (pc == null) return point;
        Vector2 origin = new Vector2(pc.worldX, pc.worldY);
        return origin + Vector2.ClampMagnitude(point - origin, MobileSkillRange(skillId, rangePx));
    }

    internal static bool TryMobileGroundCast(int skillId, int gx, int gy, float rangePx,
        bool direction, int requiredTargetId = 0)
    {
        if (!MobileReady(skillId) || NetClient.I == null) return false;
        var value = AuthoritativeProfessionSkill.Current(skillId);
        if (value != null && value.InputMode != (direction ? "direction" : "point")) return false;
        Vector2 point = new Vector2(gx, gy);
        if (requiredTargetId != 0 && !MobileTargetById(skillId, requiredTargetId,
            (direction ? MobileTargetRange(skillId, rangePx) : MobileSkillRange(skillId, rangePx)), out point)) return false;
        // Direction points encode an orientation, not a destination. Never shorten or
        // replace that direction with the selected unit when manually aiming.
        int x, y;
        if (direction) { x = Mathf.RoundToInt(point.x); y = Mathf.RoundToInt(point.y); }
        else if (!MobileGroundWirePoint(skillId, point, rangePx, out x, out y)) return false;
        NetClient.I.UseSkillAt(skillId, x, y, 0);
        return true;
    }

    // Clamp a ground point into cast range and return the exact wire coordinates.
    private static bool MobileGroundWirePoint(int skillId, Vector2 point, float rangePx, out int x, out int y)
    {
        point = ClampMobileGround(skillId, point, rangePx);
        x = Mathf.RoundToInt(point.x); y = Mathf.RoundToInt(point.y);
        float range = MobileSkillRange(skillId, rangePx);
        // Quantization can push a clamped circle edge outside its legal radius.
        // Move rounded components inward, then verify the actual wire coordinates.
        var pc = PlayerController.I;
        for (int step = 0; step < 2 && !MobileWithin(new Vector2(x, y), range); step++)
        {
            float dx = x - pc.worldX, dy = y - pc.worldY;
            if (Mathf.Abs(dx) >= Mathf.Abs(dy)) x += dx > 0 ? -1 : 1;
            else y += dy > 0 ? -1 : 1;
        }
        return MobileWithin(new Vector2(x, y), range);
    }

    internal static bool TryMobileNearestTrapCast(int skillId, float rangePx)
    {
        if (!MobileReady(skillId) || NetClient.I == null || I == null) return false;
        var value = AuthoritativeProfessionSkill.Current(skillId);
        if (value == null || value.InputMode != "trapEntity") return false;
        int nearest = 0;
        float best = float.PositiveInfinity;
        var pc = PlayerController.I;
        Vector2 origin = new Vector2(pc.worldX, pc.worldY);
        float range = MobileSkillRange(skillId, rangePx);
        foreach (var entry in I.trapPos)
        {
            if (!MobileTrapPoint(entry.Key, range, out Vector2 point)) continue;
            float distance = (point - origin).sqrMagnitude;
            if (distance < best || (distance == best && (nearest == 0 || entry.Key < nearest)))
            { nearest = entry.Key; best = distance; }
        }
        if (nearest == 0 || !MobileTrapPoint(nearest, range, out _)) return false;
        NetClient.I.UseSkill(skillId, nearest);
        return true;
    }

    private static bool MobileTrapPoint(int id, float range, out Vector2 point)
    {
        point = default;
        if (I == null || !I.trapPos.TryGetValue(id, out Vector3 position) ||
            !I.trapObj.TryGetValue(id, out GameObject visual) || visual == null || !visual.activeInHierarchy) return false;
        var pc = PlayerController.I;
        if (pc == null) return false;
        point = new Vector2(position.x * pc.ppu + pc.worldW * .5f, pc.worldH * .5f - position.y * pc.ppu);
        return MobileWithin(point, range);
    }

    internal static bool TryMobileTrapCast(int skillId, int gx, int gy, float rangePx)
    {
        if (!MobileReady(skillId) || NetClient.I == null || I == null) return false;
        var value = AuthoritativeProfessionSkill.Current(skillId);
        if (value != null && value.InputMode != "trapEntity") return false;
        if (!TryTrapAtPointerForSkill(gx, gy, out int id) ||
            !MobileTrapPoint(id, MobileSkillRange(skillId, rangePx), out _)) return false;
        NetClient.I.UseSkill(skillId, id);
        return true;
    }

    // ---- Smart-cast tap fallbacks (mobile only, smart cast ON, released without a drag) ----
    // SkillTargeting.Mobile keeps "tap with smart cast OFF cancels"; these helpers are only
    // reached after that gate. They never walk, queue, select or start auto-attack.

    // Ground skills whose cast distance is at most this many pixels are treated as
    // "short range": without any monster in reach they land at the caster's feet instead
    // of the far point. 150 covers 时之封印 10413 (range 100) and stays below ordinary
    // ranged ground skills (>= 200). Equal to the threshold counts as short.
    internal const float MobileShortRangeFeetPx = 150f;
    // Far point used only when the authority advertises an unbounded (<= 0) distance.
    internal const float MobileUnboundedFarPx = 400f;
    internal const string MobileBlinkUnreachableTip = "落点无法到达";
    internal const string MobileTargetTooFarTip = "目标太远";
    internal const string MobileNoTargetTip = "附近没有目标";
    // Server text for RejectNoTarget (server encodeRejected); correlated only for a
    // mobile blink sent within the window below.
    internal const string MobileServerNoTargetText = "没有可用的目标。";
    private const float MobileBlinkNoticeSeconds = 3f;
    private static float mobileBlinkNoticeUntil = -1f;

    private static void MobileTip(string text) => UITip.Show(text, UIScale.Factor);

    // Assassin place-trap skills (10213-10217): authoritative point + self fallback
    // (only EffectPlaceTrap advertises that pair), or the legacy "放置" circle.
    internal static bool MobilePlacesTrap(int skillId, bool legacyTrap)
    {
        var value = AuthoritativeProfessionSkill.Current(skillId);
        if (value != null) return value.InputMode == "point" && value.SelfFallback;
        return !AuthoritativeProfessionSkill.Uses(skillId) && legacyTrap;
    }

    // Point teleport (10432 phantom): point-required self-only movement without an area.
    // 10327's reveal-point variant has a circle area, so it stays an ordinary ground skill.
    internal static bool MobileBlinks(int skillId, bool legacyBlink)
    {
        var value = AuthoritativeProfessionSkill.Current(skillId);
        if (value != null)
            return value.InputMode == "point" && value.PointRequired && value.TargetSelf &&
                !value.TargetEnemy && !value.TargetTeam && (value.Area == null || value.Area.Shape == "none");
        return !AuthoritativeProfessionSkill.Uses(skillId) && legacyBlink;
    }

    // Single-target tap. Order: a heal that cannot hit the selected non-player source casts
    // on self (desktop TryFriendlyOrSelf); otherwise the existing selected -> party member ->
    // nearest search, then the existing self fallback; otherwise a tip, never auto-walk.
    internal static bool TryMobileSmartUnitCast(int skillId, float rangePx)
    {
        if (!MobileReady(skillId) || NetClient.I == null) return false;
        var value = AuthoritativeProfessionSkill.Current(skillId);
        if (value != null && value.InputMode != "entity" && value.InputMode != "self") return false;
        if (value == null || value.InputMode == "entity")
        {
            object source = TargetSelect.CurrentSourceForIndependentRuntime;
            if (source != null && !(source is RemotePlayer) && MobileSelfInsteadOfSelected(skillId))
            { NetClient.I.UseSkill(skillId, 0); return true; }
        }
        if (TryMobileUnitCast(skillId, rangePx, true)) return true;
        MobileTip(MobileSelectedOutOfRange(skillId, rangePx) ? MobileTargetTooFarTip : MobileNoTargetTip);
        return false;
    }

    private static bool MobileSelfInsteadOfSelected(int skillId)
    {
        if (CharData.hp <= 0) return false;
        var value = AuthoritativeProfessionSkill.Current(skillId);
        if (value != null) return !value.TargetEnemy && value.TargetSelf && value.SelfFallback && !value.DeadTargetOnly;
        var info = Win05.SkillInfo(skillId);
        // Desktop legacy friendly instant ignores a selected monster and sends target 0.
        return info != null && info.canEnemy != 1 && (info.canSelf == 1 || info.canFriendly == 1);
    }

    private static bool MobileSelectedOutOfRange(int skillId, float rangePx)
    {
        var pc = PlayerController.I;
        if (pc == null || I == null) return false;
        float range = MobileSkillRange(skillId, rangePx);
        object selected = TargetSelect.CurrentSourceForIndependentRuntime;
        if (selected == null && SocialClient.SelectedMemberId != 0 &&
            I.players.TryGetValue(SocialClient.SelectedMemberId, out var member)) selected = member;
        return selected != null && MobileCandidate(skillId, selected, float.PositiveInfinity, out _, out Vector2 point) &&
            !MobileWithin(point, range);
    }

    // Ground/direction tap. mapDirection is a unit vector in map pixels (Y down): the
    // movement stick if held, otherwise the facing (SkillTargeting.MobileFallbackDirection).
    internal static bool TryMobileSmartGroundCast(int skillId, float rangePx, bool direction,
        bool legacyTrap, bool legacyBlink, Vector2 mapDirection)
    {
        if (!MobileReady(skillId) || NetClient.I == null || I == null) return false;
        var value = AuthoritativeProfessionSkill.Current(skillId);
        if (value != null && value.InputMode != (direction ? "direction" : "point")) return false;
        var pc = PlayerController.I;
        Vector2 origin = new Vector2(pc.worldX, pc.worldY);
        Vector2 dir = MobileUnit(mapDirection);
        float range = MobileSkillRange(skillId, rangePx);
        if (!direction && MobilePlacesTrap(skillId, legacyTrap))
        {
            // Monster's feet (selected, then nearest) inside the trap's own cast distance;
            // otherwise own feet. The server accepts at == caster position (Dist check only).
            Vector2 at = MobileTrapMonster(range, out Vector2 monster) ? monster : origin;
            return TryMobileGroundCast(skillId, Mathf.RoundToInt(at.x), Mathf.RoundToInt(at.y), rangePx, false);
        }
        if (!direction && MobileBlinks(skillId, legacyBlink)) return TryMobileBlink(skillId, rangePx, origin, dir);
        if (TryMobileSkillTarget(skillId, rangePx, true, out int target, out Vector2 position))
            return TryMobileGroundCast(skillId, Mathf.RoundToInt(position.x), Mathf.RoundToInt(position.y),
                rangePx, direction, target);
        if (direction)
        {
            float reach = MobileTargetRange(skillId, rangePx);
            if (float.IsInfinity(reach) || reach <= 0f) reach = float.IsInfinity(range) || range <= 0f ? MobileUnboundedFarPx : range;
            Vector2 aim = origin + dir * reach;
            return TryMobileGroundCast(skillId, Mathf.RoundToInt(aim.x), Mathf.RoundToInt(aim.y), rangePx, true);
        }
        SkillTargeting.Resolve(skillId, out _, out float radius, out _, out _, out _, out _);
        if (MobileNearestMonster(skillId, range + Mathf.Max(0f, radius), origin, out Vector2 reachable))
            return MobileSendGround(skillId, reachable, rangePx); // clamped to the range edge
        if (range <= MobileShortRangeFeetPx) return MobileSendGround(skillId, origin, rangePx);
        return MobileSendGround(skillId, origin + dir * (float.IsInfinity(range) ? MobileUnboundedFarPx : range), rangePx);
    }

    private static bool MobileSendGround(int skillId, Vector2 point, float rangePx)
    {
        if (!MobileGroundWirePoint(skillId, point, rangePx, out int x, out int y)) return false;
        NetClient.I.UseSkillAt(skillId, x, y, 0);
        return true;
    }

    private static Vector2 MobileUnit(Vector2 v)
    {
        float m = Mathf.Sqrt(v.sqrMagnitude);
        return m > .0001f ? new Vector2(v.x / m, v.y / m) : new Vector2(1f, 0f);
    }

    // Blink to the farthest legal point along the stick/facing. A client-predicted
    // unwalkable landing is refused with a tip; a later server NoTarget also tips.
    private static bool TryMobileBlink(int skillId, float rangePx, Vector2 origin, Vector2 dir)
    {
        float range = MobileSkillRange(skillId, rangePx);
        float reach = float.IsInfinity(range) ? MobileUnboundedFarPx : range;
        if (!MobileGroundWirePoint(skillId, origin + dir * reach, rangePx, out int x, out int y)) return false;
        if (!PlayerController.I.MobileLandingWalkable(x, y)) { MobileTip(MobileBlinkUnreachableTip); return false; }
        NetClient.I.UseSkillAt(skillId, x, y, 0);
        mobileBlinkNoticeUntil = Time.unscaledTime + MobileBlinkNoticeSeconds;
        return true;
    }

    // Called for every 0x8008 server text. Only a pending mobile blink reacts, so desktop
    // and every other notice keep their existing chat-only presentation.
    internal static void ObserveMobileSkillNotice(string text)
    {
        if (mobileBlinkNoticeUntil < 0f) return;
        bool live = Time.unscaledTime <= mobileBlinkNoticeUntil;
        if (!live) { mobileBlinkNoticeUntil = -1f; return; }
        if (text != MobileServerNoTargetText) return;
        mobileBlinkNoticeUntil = -1f;
        MobileTip(MobileBlinkUnreachableTip);
    }

    private static bool MobileTrapMonster(float range, out Vector2 point)
    {
        point = default;
        var pc = PlayerController.I;
        Vector2 origin = new Vector2(pc.worldX, pc.worldY);
        if (TargetSelect.CurrentSourceForIndependentRuntime is MonsterEntity selected &&
            MobileTrapCandidate(selected, range, out point)) return true;
        int best = 0; float bestDistance = float.PositiveInfinity;
        foreach (var monster in I.monsters.Values)
        {
            if (!MobileTrapCandidate(monster, range, out Vector2 candidate)) continue;
            float distance = (candidate - origin).sqrMagnitude;
            if (distance < bestDistance || (distance == bestDistance && monster.id < best))
            { best = monster.id; bestDistance = distance; point = candidate; }
        }
        return best != 0;
    }

    // Traps hurt monsters but the place-trap row need not advertise TargetEnemy.
    private static bool MobileTrapCandidate(MonsterEntity monster, float range, out Vector2 point)
    {
        point = default;
        if (monster == null || monster.id == 0 || !monster.gameObject.activeInHierarchy || monster.hp <= 0 || monster.NoAttack) return false;
        point = new Vector2(monster.worldX, monster.worldY);
        return MobileWithin(point, range);
    }

    private static bool MobileNearestMonster(int skillId, float reach, Vector2 origin, out Vector2 point)
    {
        point = default;
        int best = 0; float bestDistance = float.PositiveInfinity;
        foreach (var monster in I.monsters.Values)
        {
            if (!MobileCandidate(skillId, monster, reach, out int id, out Vector2 candidate)) continue;
            float distance = (candidate - origin).sqrMagnitude;
            if (distance < bestDistance || (distance == bestDistance && id < best))
            { best = id; bestDistance = distance; point = candidate; }
        }
        return best != 0;
    }
}
}
