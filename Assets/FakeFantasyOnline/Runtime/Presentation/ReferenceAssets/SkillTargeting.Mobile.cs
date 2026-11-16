using UnityEngine;

namespace FakeFantasyOnline.Presentation.ReferenceAssets
{
    public sealed partial class SkillTargeting
    {
        private static int mobileSlot = -1;
        private static int mobileSkill;
        private static int mobileKind;
        private static Aim mobileMode;
        private static Vector2 mobileAimDelta;
        internal static bool MobileHotSlotActive => mobileSlot >= 0;

        public static void BeginMobileHotSlot(int slot)
        {
            ClientInput.Refresh();
            CancelMobileHotSlot();
            if (!MobileClientPresentation.Enabled) return;
            // A cooling skill gets the desktop "该技能正在冷却中" chat tip (same throttle).
            if (!GameHud.MobileHotSlotUsable(slot)) { GameHud.TipMobileHotSlotCooldown(slot); return; }
            mobileSlot = slot;
            mobileSkill = GameHud.hotSkill[slot];
            mobileKind = GameHud.hotKind[slot];
            if (GameHud.hotKind[slot] != 0) return;
            mobileMode = ResolveMobile(mobileSkill, out float range, out float radius, out float angle,
                out float length, out float width, out bool trap);
            if (mobileMode == Aim.Unavailable) { CancelMobileHotSlot(); return; }
            if (mobileMode == Aim.Instant) return;
            // Prepare a preview only. No target choice or cast occurs on pointer down.
            ClientInput.SetSkillAim(MobileAimPosition(Vector2.zero), false, false);
            Begin(mobileSkill, mobileMode, range, mobileMode == Aim.Single || mobileMode == Aim.Trap ? 24f : radius, angle, length, width, trap);
        }

        internal static Vector2 MobileAimPosition(Vector2 delta)
        {
            mobileAimDelta = delta;
            PlayerController pc = PlayerController.I;
            if (pc == null || Camera.main == null) return new Vector2(Screen.width * .5f, Screen.height * .5f);
            Vector3 feet = new Vector3((pc.worldX - pc.worldW * .5f) / pc.ppu,
                (pc.worldH * .5f - pc.worldY) / pc.ppu, 0f);
            Vector2 origin = Camera.main.WorldToScreenPoint(feet);
            float range = I != null && Active ? I.rangePx : DefaultRange;
            if (float.IsInfinity(range) || range <= 0f) range = DefaultRange;
            Vector2 edge = Camera.main.WorldToScreenPoint(feet + new Vector3(range / pc.ppu, 0f, 0f));
            float screenRange = (edge - origin).magnitude;
            // A neutral directional press still needs a fresh, nondegenerate footprint.
            // FaceOct uses map Y-down; screen Y points up.
            if (delta.sqrMagnitude < .000001f && mobileMode == Aim.Direction)
            {
                Vector2 heading = MobileFallbackDirection();
                return origin + new Vector2(heading.x, -heading.y) * screenRange;
            }
            return origin + Vector2.ClampMagnitude(delta / (120f * MobileClientPresentation.Scale), 1f) * screenRange;
        }

        public static void ReleaseMobileHotSlot(Vector2 screenPosition, bool dragged)
        {
            int slot = mobileSlot;
            int skill = mobileSkill;
            if (slot < 0) return;
            if (!GameHud.MobileHotSlotUsable(slot) || GameHud.hotSkill[slot] != skill || GameHud.hotKind[slot] != mobileKind)
            { CancelMobileHotSlot(); return; }
            GameSettings.EnsureLoaded();
            Aim aim = ResolveMobile(skill, out float range, out _, out _, out _, out _, out bool trap);
            if (GameHud.hotKind[slot] != 0)
            { CancelMobileHotSlot(); GameHud.UseHotSlot(slot); return; }
            if (aim == Aim.Instant)
            {
                CancelMobileHotSlot();
                // A genuine self/instant action never borrows a selected unit.
                if (!AuthoritativeProfessionSkill.Uses(skill) || AuthoritativeProfessionSkill.LearnedActive(skill))
                    NetClient.I.UseSkill(skill, 0);
                return;
            }
            // Smart cast ON: a tap uses the release-time mode, so an equipment variant that
            // changed the mode while held (e.g. self -> point) still takes the tap fallbacks.
            if (!dragged && GameSettings.SmartCast && aim != Aim.Unavailable) mobileMode = aim;
            if (aim != mobileMode || aim == Aim.Unavailable || (!dragged && !GameSettings.SmartCast))
            { CancelMobileHotSlot(); return; }
            float effectiveRange = AuthoritativeProfessionSkill.Uses(skill)
                ? (range > 0f ? range : float.PositiveInfinity) : range > 0f ? range : DefaultRange;
            PlayerController pc = PlayerController.I;
            if (pc == null || Camera.main == null) { CancelMobileHotSlot(); return; }
            Vector3 world = Camera.main.ScreenToWorldPoint(screenPosition);
            int gx = Mathf.RoundToInt(world.x * pc.ppu + pc.worldW * .5f);
            int gy = Mathf.RoundToInt(pc.worldH * .5f - world.y * pc.ppu);
            if (aim == Aim.Single)
            {
                if (dragged) CombatWorld.TryMobileUnitCastAt(skill, gx, gy, effectiveRange);
                else CombatWorld.TryMobileSmartUnitCast(skill, effectiveRange);
            }
            else if (aim == Aim.Trap)
            {
                if (dragged) CombatWorld.TryMobileTrapCast(skill, gx, gy, effectiveRange);
                else CombatWorld.TryMobileNearestTrapCast(skill, effectiveRange);
            }
            else if (dragged)
                CombatWorld.TryMobileGroundCast(skill, gx, gy, effectiveRange, aim == Aim.Direction);
            else
            {
                Win05.SkInfo info = AuthoritativeProfessionSkill.Uses(skill) ? null : Win05.SkillInfo(skill);
                CombatWorld.TryMobileSmartGroundCast(skill, effectiveRange, aim == Aim.Direction,
                    trap, info != null && IsBlinkSkill(info), MobileFallbackDirection());
            }
            CancelMobileHotSlot();
        }

        // Unit map-pixel direction (Y down) for smart-tap fallbacks and the neutral
        // direction preview: the movement stick while held, otherwise the facing octant.
        internal static Vector2 MobileFallbackDirection()
        {
            if (ClientInput.JoystickHeld)
            {
                Vector2 axis = ClientInput.MovementAxis;
                float magnitude = Mathf.Sqrt(axis.sqrMagnitude);
                // Screen up is map north (Y down), as in the stick movement adapter.
                if (magnitude > .01f) return new Vector2(axis.x / magnitude, -axis.y / magnitude);
            }
            PlayerController pc = PlayerController.I;
            float facing = (pc != null ? pc.FaceOct : 0) * 45f * Mathf.Deg2Rad;
            return new Vector2(Mathf.Cos(facing), Mathf.Sin(facing));
        }

        private static Aim ResolveMobile(int skill, out float range, out float radius, out float angle,
            out float length, out float width, out bool trap)
        {
            Aim aim=Resolve(skill,out range,out radius,out angle,out length,out width,out trap);
            if (!AuthoritativeProfessionSkill.Uses(skill) && aim==Aim.Instant)
            {
                Win05.SkInfo info=Win05.SkillInfo(skill);
                if (info!=null && info.castkind!=0 && info.canFriendly==1 && info.canEnemy==0 && !SelfCenteredCircle(info))
                    return Aim.Single;
            }
            return aim;
        }

        public static void CancelMobileHotSlot()
        {
            mobileSlot = -1;
            mobileSkill = 0;
            mobileAimDelta = Vector2.zero;
            if (I != null && Active) I.End();
            ClientInput.ClearSkillAim();
        }
    }
}
