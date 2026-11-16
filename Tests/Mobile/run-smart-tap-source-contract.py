#!/usr/bin/env python3
"""Source wiring for mobile smart-cast tap fallbacks (behavior is covered by the
mobile-action and mobile-cast contracts)."""
from pathlib import Path
root = Path(__file__).resolve().parents[2]
p = root / 'Assets/FakeFantasyOnline/Runtime/Presentation/ReferenceAssets'
mobile = (p / 'SkillTargeting.Mobile.cs').read_text()
# Smart cast OFF: a tap still cancels (kept verbatim).
assert 'if (aim != mobileMode || aim == Aim.Unavailable || (!dragged && !GameSettings.SmartCast))\n            { CancelMobileHotSlot(); return; }' in mobile
assert mobile.index('if (!dragged && GameSettings.SmartCast && aim != Aim.Unavailable) mobileMode = aim;') < mobile.index('(!dragged && !GameSettings.SmartCast)')
assert 'CombatWorld.TryMobileSmartUnitCast(skill, effectiveRange)' in mobile
assert 'CombatWorld.TryMobileSmartGroundCast(skill, effectiveRange, aim == Aim.Direction,' in mobile
assert 'GameHud.TipMobileHotSlotCooldown(slot)' in mobile
admission = (p / 'GameHud.HotbarUseAdmission.cs').read_text()
desktop = admission[admission.index('public static void UseHotSlot(int idx)'):]
helper = admission[admission.index('internal static void TipMobileHotSlotCooldown'):admission.index('public static void UseHotSlot(int idx)')]
line = 'ChatUI.Add("系统", "该技能正在冷却中", new Color(1f, 180f / 255f, 90f / 255f, 1f), "", null);'
assert line in desktop and line in helper, 'mobile cooldown tip must equal the desktop chat line'
assert 'Time.unscaledTime - _lastCdMsgT > 0.8f' in helper and 'hotKind[slot] == 2' in helper
assert 'TipMobileHotSlotCooldown' not in desktop, 'desktop UseHotSlot is unchanged'
notice = (p / 'ReferenceWorldReceiveOwner.NpcNotice.cs').read_text()
assert notice.index('ReferenceNpcNoticeReceipt.ReceiveNotice(text, displayMode, noticeDialogAtReceipt);') < notice.index('CombatWorld.ObserveMobileSkillNotice(text);')
casting = (p / 'CombatWorld.MobileCasting.cs').read_text()
assert 'MobileServerNoTargetText = "没有可用的目标。"' in casting
server = root.parent / 'server/server/internal/protocol/encode.go'
if server.exists():
    assert 'event.RejectNoTarget:              "没有可用的目标。"' in server.read_text(), 'server NoTarget text drifted'
assert 'internal bool MobileLandingWalkable(float wx, float wy) => IsWalkable(wx, wy);' in (p / 'PlayerController.Displacement.cs').read_text()
print('PASS mobile smart-tap source wiring')
