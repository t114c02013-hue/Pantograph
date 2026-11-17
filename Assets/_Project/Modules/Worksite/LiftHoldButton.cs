using PantographSim.Core;
using UnityEngine;

namespace PantographSim.Worksite
{
    /// <summary>
    /// terry 2026-11-17：升降盒實體按鈕（LiftControlBox/Btn_Up、Btn_Down）。VR 射線指著按鈕按住扳機＝升／降（LiftControl.Send），
    /// 放開扳機或射線移開就停（LiftControl.Release，最新距離與 Stop 同一批）。取代舊的浮空升降面板；▲ 被安全聯鎖擋住時顯示原因。
    /// 桌機仍用畫面上的升降控制器與 PageUp／PageDown。
    /// </summary>
    public class LiftHoldButton : SiteObject
    {
        [SerializeField] string command = "Up";
        bool holding;

        public string Command => command;
        public void SetCommand(string cmd) => command = cmd;

        protected override void OnBareHand(ActionRequested e) { }   // 按下由 Update 依「扳機按住＋射線指著」判斷，點一下不做別的事

        void Update()
        {
            var s = State;
            if (!bound || s == null) return;
            bool pressing = Pressing(InputMode.XrActive, PointerState.XrTriggerHeld, s.Get("ui.hover_id"), Id);
            if (pressing == holding) return;
            holding = pressing;
            if (pressing)
            {
                if (command == "Up" && LiftControl.UpLocked(s)) Toast(LiftControl.UpBlockReason(s));
                LiftControl.Send(s, command);
            }
            else LiftControl.Release(s);
        }

        protected override void OnDisable()
        {
            if (holding && State != null) LiftControl.Release(State);
            holding = false;
            base.OnDisable();
        }

        /// <summary>按住中：VR、扳機按住、射線正指著這顆鈕（純函式，測試用）。</summary>
        public static bool Pressing(bool xr, bool triggerHeld, string hoverId, string id) => xr && triggerHeld && !string.IsNullOrEmpty(id) && hoverId == id;
    }
}
