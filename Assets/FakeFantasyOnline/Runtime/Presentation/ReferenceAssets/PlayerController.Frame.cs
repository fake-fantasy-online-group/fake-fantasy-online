using UnityEngine;

namespace FakeFantasyOnline.Presentation.ReferenceAssets
{

public partial class PlayerController
{
    // The real original component message. It does not require an admitted window,
    // frame projection or avatar view, and no host manually invokes this frame.
    private void Update()
    {
        if (_apVersion != CharData.apVersion) LoadFrames();
        UpdateFrameTintForIndependentRuntime();

        bool gameplayInputBlocked = MobileClientPresentation.GameplayInputBlocked;
        if (!gameplayInputBlocked && Input.GetKeyDown(KeyCode.F11) && !ChatUI.TypingNow &&
            !Win05.GmTyping && GUIUtility.keyboardControl == 0)
        {
            int nextMode = unchecked(CharData.nameMode + 1) % CharData.NAMEMODE_COUNT;
            CharData.nameMode = nextMode;
            string feedback = "其他玩家显示: " + CharData.NAMEMODE_TIPS[nextMode];
            ChatUI.Add("系统", feedback,
                new Color(180f / 255f, 220f / 255f, 1f, 1f), "", null);
            CharData.SetPref("namemode_", CharData.nameMode);
        }

        // Frames that cannot move (death, ride anchor, work, immobile) land a running dash at once:
        // the server already holds that position and nothing may freeze the sprite mid-way.
        if (dead || CharData.rideAnchorId != 0 || workSkill != 0 || CharData.immobile != 0)
            FinishDashForIndependentRuntime();

        if (dead)
        {
            CancelMobileInput();
            UpdateDeadMovementForIndependentRuntime();
            UpdateAnim(0f, 0f, false);
            UpdateBuffAura();
            return;
        }
        if (CharData.rideAnchorId != 0)
        {
            CancelMobileInput();
            FollowRideAnchor();
            path.Clear();
            moveToTarget = false;
            followMode = false;
            followId = 0;
            if (sr) sr.sortingOrder = GroupBase();
            IsMoving = false;
            UpdateAnim(0f, 0f, false);
            UpdateBuffAura();
            return;
        }
        if (workSkill != 0)
        {
            CancelMobileInput();
            UpdateWork();
            if (!gameplayInputBlocked && Input.GetMouseButtonDown(1) && !SysMsgBox.Visible && !OverAnyUI())
                SysMsgBox.Show("是否要结束打工？", CancelWork, null);
            UpdateAnim(0f, 0f, false);
            return;
        }
        if (CharData.immobile != 0)
        {
            CancelMobileInput();
            path.Clear();
            moveToTarget = false;
            pathIdx = 0;
            pendHops = 0;
            CombatWorld.StopAttack();
            sitting = false;
            UpdateAnim(0f, 0f, false);
            UpdateBuffAura();
            return;
        }

        if (!gameplayInputBlocked) HandleSitKey();
        UpdateLocalStallForIndependentRuntime();
        if (!gameplayInputBlocked)
        {
            HandleGlowToggleKeyForIndependentRuntime();
            HandleTitleToggleKey();
            HandlePickupKey();
        }
        if (CharData.riding) sitting = false;
        UpdateSittingForIndependentRuntime();

        if (!gameplayInputBlocked) UpdatePointerFrame();
        UpdateMobileMovement();
        ApplyChantMovementForIndependentRuntime();
        ApplyApproachForIndependentRuntime();
        AdvanceFollowForIndependentRuntime();
        StopApproachForIndependentRuntime();
        DisplacementObservation step = AdvanceDisplacementForIndependentRuntime();
        AdvancePickupForIndependentRuntime();
        if (AdvanceTransferForIndependentRuntime()) return;
        ProjectMovementForIndependentRuntime();
        if (sr) sr.sortingOrder = GroupBase();
        PublishMovingForIndependentRuntime(step);
        UpdateAnim(step.X, step.Y, step.Moving);
        UpdateBuffAura();
    }
}

}
