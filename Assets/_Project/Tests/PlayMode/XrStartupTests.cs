using System.Collections;
using System.Linq;
using NUnit.Framework;
using PantographSim.Core;
using PantographSim.Data;
using PantographSim.XR;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace PantographSim.Tests
{
    /// <summary>2026-11-04 試玩修正 第 0 點：VR 開場時序（XrStartupSequencer）。用模擬的追蹤（ProbeOverride）跑真場景。</summary>
    public class XrStartupTests
    {
        const string Scene = "SC_CarbonStripSlice";
        bool tracked; float headY;

        [SetUp]
        public void SetUp()
        {
            tracked = false; headY = 0f;
            XrStartupSequencer.ProbeOverride = () => (tracked, headY);
            XrModeSwitch.SimulateRequested = true;
        }

        [TearDown]
        public void TearDown()
        {
            XrStartupSequencer.ProbeOverride = null;
            XrModeSwitch.SimulateRequested = false;
        }

        static XrRig Rig => Object.FindObjectOfType<XrRig>(true);
        static Vector3 Point(string id) => Object.FindObjectsOfType<XrTeleportPoint>(true).First(p => p.PointId == id).transform.position;
        static PanelLayout Layout => Resources.Load<PanelLayout>(PanelLayout.ResourceName);

        static float Flat(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;

        IEnumerator Boot(Vector3 headInRoom, string startStation = null)
        {
            SceneManager.LoadScene(Scene);
            for (int i = 0; i < 10; i++) yield return null;
            if (startStation != null) Sim.State.Set(SimIds.CourseStartStation, startStation);
            Rig.Head.localPosition = headInRoom;
            headY = headInRoom.y;
        }

        IEnumerator WaitReady()
        {
            for (float t = Time.realtimeSinceStartup; Time.realtimeSinceStartup - t < Layout.startupTimeoutSec + 3f && !Sim.State.GetBool(XrStartupSequencer.ReadyKey);) yield return null;
            Assert.IsTrue(Sim.State.GetBool(XrStartupSequencer.ReadyKey), "開場要走完");
            yield return null;
        }

        static Transform Dialog() { Assert.IsTrue(Sim.Registry.TryGetTransform("xr.panel.dialog", out var t), "對話框要登記"); return t; }

        [UnityTest]
        public IEnumerator TrackingLate_NothingPlacedBefore_HeadAtStartAndCardInFrontAfter()
        {
            yield return Boot(new Vector3(0f, 1.6f, 0f));
            for (float t = Time.realtimeSinceStartup; Time.realtimeSinceStartup - t < 2f;) yield return null;
            Assert.IsFalse(InputMode.XrActive, "追蹤有效之前不切 VR 模式");
            Assert.IsFalse(Sim.State.GetBool(XrStartupSequencer.ReadyKey));
            Assert.AreEqual("", Sim.State.Get("xr.point"), "追蹤有效之前不擺人");
            tracked = true;
            yield return WaitReady();
            Assert.IsTrue(InputMode.XrActive);
            Assert.AreEqual("tp.platform.lift", Sim.State.Get("xr.point"));
            Assert.Less(Flat(Rig.Head.position, Point("tp.platform.lift")), 0.05f, "頭在開場站點中心");
            Assert.AreEqual(Layout.taskCardDistance, Flat(Dialog().position, Rig.Head.position), 0.05f, "任務卡在頭前");
            Assert.AreEqual(1.0f, Layout.taskCardDistance, 1e-4f, "8.5：眼前 1.0 m");
            Assert.AreEqual(0.15f, Layout.taskCardBelowEye, 1e-4f, "8.5：眼下 0.15 m");
            var to = Dialog().position - Rig.Head.position; to.y = 0f;
            var f = Rig.Head.forward; f.y = 0f;
            Assert.Less(Vector3.Angle(f, to), 3f, "任務卡在視線正前方");
            Assert.AreEqual(Rig.Head.position.y - Layout.taskCardBelowEye, Dialog().position.y, 0.05f, "比眼睛低 0.15 m");

            var before = Dialog().position;
            Rig.Head.Rotate(0f, 90f, 0f);
            for (int i = 0; i < 10; i++) yield return null;
            Assert.Less((Dialog().position - before).magnitude, 1e-3f, "頭轉了，任務卡固定不動");
        }

        /// <summary>第 1 點：沒有重力、不會一直掉；Origin 掉到地板下 1 m 以下就放回站點；頭走出範圍被推回。</summary>
        [UnityTest]
        public IEnumerator NoFall_SafetyNetReturnsToStation_HeadPushedBack()
        {
            yield return Boot(new Vector3(0f, 1.6f, 0f));
            tracked = true;
            yield return WaitReady();
            var origin = Rig.Head.parent.parent;
            float y = origin.position.y;
            for (int i = 0; i < 30; i++) yield return null;
            Assert.AreEqual(y, origin.position.y, 1e-4f, "沒有重力");
            origin.position += Vector3.down * 5f;
            yield return null; yield return null;
            Assert.AreEqual(y, origin.position.y, 0.01f, "下一個 tick 回到站點");

            var def = Resources.Load<BoundaryDef>(BoundaryDef.ResourceName);
            var before = Rig.Head.position;
            origin.position += Vector3.left * 2f;   // 頭走到平台外面
            yield return null; yield return null;
            Assert.Less(HeadBoundaryPusher.Push(def.closed, Rig.Head.position).magnitude, 0.01f, "頭被推回範圍內");
            Assert.AreEqual(before.y, Rig.Head.position.y, 0.01f, "只推水平");
        }

        /// <summary>第 3 點：作業單第一次打開在眼前 0.5 m；移動後位置不變；關掉再開同一個位置；傳送後相對學員不變。</summary>
        [UnityTest]
        public IEnumerator WorkOrder_OpensInFront_StaysWhereMoved_FollowsStation()
        {
            yield return Boot(new Vector3(0f, 1.6f, 0f));
            tracked = true;
            yield return WaitReady();
            Assert.IsTrue(Sim.Registry.TryGetTransform("xr.panel.workorder", out var clip));
            Sim.State.SetBool("training.running", true);
            Sim.State.SetBool("ui.workorder_open", true);
            for (int i = 0; i < 5; i++) yield return null;
            Assert.AreEqual(0.5f, Flat(clip.position, Rig.Head.position), 0.05f, "8.5：眼前 0.5 m");
            Assert.AreEqual(Rig.Head.position.y - 0.15f, clip.position.y, 0.05f, "8.5：眼下 0.15 m");

            var panels = Object.FindObjectOfType<XrPanels>();
            var moved = clip.position + Rig.Head.right * 0.3f;
            panels.MovePanel("workorder", moved, clip.rotation);
            for (int i = 0; i < 10; i++) yield return null;
            Assert.Less((clip.position - moved).magnitude, 1e-3f, "放開就停在原地，不會掉也不會彈回");
            Sim.State.SetBool("ui.workorder_open", false);
            for (int i = 0; i < 3; i++) yield return null;
            Sim.State.SetBool("ui.workorder_open", true);
            for (int i = 0; i < 3; i++) yield return null;
            Assert.Less((clip.position - moved).magnitude, 1e-3f, "關掉再開在同一個位置");

            var tp = Object.FindObjectOfType<XrTeleport>();
            var (before, _) = PanelLogic.ToLocal(tp.Find("tp.platform.lift").transform, clip.position, clip.rotation);
            var rack = tp.Find("tp.platform.anchor");
            tp.TeleportTo(rack.transform.position, rack.transform.rotation, rack, immediate: true);
            for (int i = 0; i < 5; i++) yield return null;
            var (after, _) = PanelLogic.ToLocal(rack.transform, clip.position, clip.rotation);
            Assert.Less((after - before).magnitude, 0.01f, "傳送之後相對學員的位置不變");
        }

        /// <summary>第 4 點：手靠近工具袋：訓練沒開始會高亮、震動、提示，拿不到工具；開始後按握把拿出、在格子裡放開放回。</summary>
        [UnityTest]
        public IEnumerator Pouch_HoverHintBeforeStart_TakeAndReturnAfter()
        {
            yield return Boot(new Vector3(0f, 1.6f, 0f));
            tracked = true;
            yield return WaitReady();
            yield return null;
            var hover = Object.FindObjectOfType<XrPouchHover>();
            Assert.IsTrue(Sim.Registry.TryGetPosition("env.tool_rack.slot_6", out var slot));
            Rig.LeftHand.position = Vector3.zero; Rig.RightHand.position = slot;
            for (int i = 0; i < 3; i++) yield return null;
            Assert.IsTrue(Sim.Registry.TryGetPosition("env.tool_rack.slot_6", out slot));
            Rig.RightHand.position = slot;
            yield return null;
            Assert.AreEqual(6f, Sim.State.GetFloat(XrPouchHover.SlotKey), "指到第 6 格");
            Assert.GreaterOrEqual(hover.HoverCount, 1, "輕震一次");
            Assert.AreEqual(ToolPouchDef.Load().notStartedHint, Sim.State.Get("ui.toast"), "還沒開始：提示");
            XrPlayer.ScriptedFrame = new XrFrame { rightGrip = true };
            yield return null; yield return null;
            XrPlayer.ScriptedFrame = new XrFrame();
            yield return null;
            Assert.AreEqual("", Sim.State.Get(SimIds.ActiveTool), "還沒開始拿不到工具");

            Sim.State.SetBool("training.running", true);
            XrPlayer.ScriptedFrame = new XrFrame { rightGrip = true };
            yield return null; yield return null;
            Assert.AreNotEqual("", Sim.State.Get(SimIds.ActiveTool), "按握把拿出工具");
            XrPlayer.ScriptedFrame = new XrFrame();
            yield return null; yield return null;
            XrPlayer.ScriptedFrame = null;
        }

        /// <summary>第 5 點：原廠模型掛在控制器上（Transform 0、錨點和報告一致、方塊拿掉），扳機按到底模型跟著到 max。</summary>
        [UnityTest]
        public IEnumerator Controller_ModelMounted_TriggerMoves()
        {
            yield return Boot(new Vector3(0f, 1.6f, 0f));
            tracked = true;
            yield return WaitReady();
            var right = Rig.RightHand;
            var model = right.GetComponentInChildren<XrControllerVisual>(true);
            Assert.NotNull(model, "右手有模型");
            Assert.AreEqual("Visual_Offset", model.transform.parent.name);
            Assert.AreEqual(Vector3.zero, model.transform.localPosition);
            Assert.AreEqual(Quaternion.identity, model.transform.localRotation);
            Assert.IsNull(right.Find("Ring"), "舊的方塊和環拿掉");
            Assert.AreEqual(0, model.GetComponentsInChildren<TextMesh>(true).Length, "按鍵說明不放在模型上");
            StringAssert.Contains("＝", Sim.State.Get("xr.keys.card"), "說明在小卡上");
            Assert.IsNotNull(Rig.LeftHand.GetComponentInChildren<XrControllerVisual>(true), "左手有模型");
            var nodes = model.GetComponentsInChildren<Transform>(true);
            Transform N(string n) => System.Array.Find(nodes, t => t.name == n);
            var lbl = right.InverseTransformPoint(N("LBL_Trigger").position) * 1000f;
            Assert.Less((lbl - new Vector3(-12.3f, -48.3f, 58.7f)).magnitude, 1f, "錨點和報告一致（mm）：" + lbl);
            var b = model.GetComponentInChildren<Renderer>().bounds;
            foreach (var r in model.GetComponentsInChildren<Renderer>()) if (r.GetComponent<TextMesh>() == null) b.Encapsulate(r.bounds);
            Assert.Less(b.size.magnitude, 0.4f, "大小是控制器的大小：" + b.size);
            Assert.Greater(b.size.magnitude, 0.05f, "大小是控制器的大小：" + b.size);

            XrControllerVisual.Scripted = new XrControllerVisual.Buttons { trigger = 1f };
            yield return null; yield return null;
            XrControllerVisual.Scripted = null;
            Assert.Less((N("xr_standard_trigger_pressed_value").localRotation.eulerAngles - N("xr_standard_trigger_pressed_max").localRotation.eulerAngles).magnitude, 0.01f, "扳機到底");
        }

        /// <summary>terry 試玩：身上的工具實走一次：左右手靠近工具袋每一格、按握把拿出、在格子放開放回；腰包、胸前扣環也按得到。教學模式手在 0.30 m 內就拿到這一步要的工具。</summary>
        [UnityTest]
        public IEnumerator BodyItems_Walkthrough_BothHands()
        {
            yield return Boot(new Vector3(0f, 1.6f, 0f));
            tracked = true;
            yield return WaitReady();
            Sim.State.SetBool("training.running", true);
            Sim.State.SetBool("xr.tutorial.active", false);
            yield return null;
            XrPlayer.ScriptedFrame = new XrFrame();
            Rig.Head.position = Rig.Head.position;   // 工具袋跟著頭
            yield return null; yield return null;
            Assert.IsTrue(Sim.Registry.TryGetTransform("env.tool_bag", out var bag));
            var slots = SimIds.RackSlotNumbers(Sim.State).Where(k => Sim.Registry.TryGetTransform("env.tool_rack.slot_" + k, out var t) && t.IsChildOf(bag)).ToArray();
            Assert.Greater(slots.Length, 3, "工具袋有格子");
            Assert.Less(Rig.Head.position.y - bag.position.y, 0.62f, "手自然下垂搆得到");
            foreach (bool left in new[] { false, true })
                foreach (int k in slots)
                {
                    var hand = left ? Rig.LeftHand : Rig.RightHand;
                    var other = left ? Rig.RightHand : Rig.LeftHand;
                    Sim.Registry.TryGetPosition("env.tool_rack.slot_" + k, out var at);
                    other.position = at + Vector3.up * 2f;
                    hand.position = at + new Vector3(0.02f, 0.02f, 0f);
                    yield return null;
                    XrPlayer.ScriptedFrame = left ? new XrFrame { leftGrip = true } : new XrFrame { rightGrip = true };
                    yield return null; yield return null;
                    XrPlayer.ScriptedFrame = new XrFrame();
                    yield return null; yield return null;
                    Sim.State.Set("ui.tutorial.tool", "");
                    string held = Sim.State.Get(SimIds.ActiveTool);
                    Assert.AreNotEqual("", held, (left ? "左手" : "右手") + "拿不到第 " + k + " 格");
                    XrPlayer.ScriptedFrame = left ? new XrFrame { leftGrip = true } : new XrFrame { rightGrip = true };
                    yield return null; yield return null;
                    XrPlayer.ScriptedFrame = new XrFrame();
                    yield return null; yield return null;
                    Assert.AreEqual("", Sim.State.Get(SimIds.ActiveTool), (left ? "左手" : "右手") + "放不回第 " + k + " 格");
                }

            int asked = 0; string target = "";
            Sim.Bus.Subscribe<ActionRequested>(e => { asked++; target = e.targetId; });
            foreach (bool left in new[] { false, true })
                foreach (var id in new[] { "env.waist_pouch", PantographSim.Core.BodyRings.ChestRing })
                {
                    var hand = left ? Rig.LeftHand : Rig.RightHand;
                    (left ? Rig.RightHand : Rig.LeftHand).position = Vector3.up * 50f;
                    Assert.IsTrue(Sim.Registry.TryGetPosition(id, out var at), id);
                    hand.position = at;
                    asked = 0;
                    XrPlayer.ScriptedFrame = left ? new XrFrame { leftGrip = true } : new XrFrame { rightGrip = true };
                    yield return null; yield return null;
                    XrPlayer.ScriptedFrame = new XrFrame();
                    yield return null; yield return null;
                    Assert.Greater(asked, 0, id + (left ? " 左手" : " 右手") + "按握把沒有反應");
                }

            Sim.State.Set("training.mode", "tutorial");
            Sim.Bus.Publish(new HighlightRequested { text = "env.tool_rack.slot_" + slots[0] });
            Rig.LeftHand.position = Vector3.up * 50f;
            yield return null;
            Sim.Registry.TryGetPosition("env.tool_rack.slot_" + slots[0], out var want);
            Rig.RightHand.position = want + Vector3.right * 0.25f;
            yield return null;
            Assert.AreEqual(slots[0], (int)Sim.State.GetFloat(XrPouchHover.TargetKey), "記下這一步要拿的格子");
            // CSR_02 這種步驟沒寫目標：小動作的目標比 StepStarted 先到，StepStarted 不能把它清掉（terry 試玩拿錯工具的原因）
            var onStep = typeof(XrPouchHover).GetMethod("OnStep", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            onStep.Invoke(Object.FindObjectOfType<XrPouchHover>(), new object[] { new StepStarted() });
            Assert.AreEqual(slots[0], (int)Sim.State.GetFloat(XrPouchHover.TargetKey), "沒寫目標的步驟不清掉小動作的目標");
            StringAssert.Contains("工具袋", Sim.State.Get("ui.toast"), "提示怎麼拿");
            XrPlayer.ScriptedFrame = new XrFrame { rightGrip = true };
            yield return null; yield return null;
            Assert.AreNotEqual("", Sim.State.Get(SimIds.ActiveTool), "手在附近就拿到這一步要的工具");
            XrPlayer.ScriptedFrame = null;
        }

        /// <summary>e、f、g：作業單不在視線內打開時回到眼前；教學拿錯工具提示正確工具和位置；已到站按「找目標」有提示。</summary>
        [UnityTest]
        public IEnumerator WorkOrderBackInView_WrongToolHint_FocusAtStation()
        {
            yield return Boot(new Vector3(0f, 1.6f, 0f));
            tracked = true;
            yield return WaitReady();
            Sim.State.SetBool("training.running", true);
            Sim.State.SetBool("xr.tutorial.active", false);
            Sim.State.Set("training.mode", "tutorial");
            Assert.IsTrue(Sim.Registry.TryGetTransform("xr.panel.workorder", out var clip));
            Sim.State.SetBool("ui.workorder_open", true);
            for (int i = 0; i < 5; i++) yield return null;
            Sim.State.SetBool("ui.workorder_open", false);
            for (int i = 0; i < 3; i++) yield return null;
            Object.FindObjectOfType<XrPanels>().MovePanel("workorder", Rig.Head.position - Rig.Head.forward * 0.6f, clip.rotation);
            Sim.State.SetBool("ui.workorder_open", true);
            for (int i = 0; i < 3; i++) yield return null;
            Assert.Greater(Vector3.Dot((clip.position - Rig.Head.position).normalized, Rig.Head.forward), 0.5f, "在背後打開要回到眼前");

            Sim.State.Set("hint.sub_tool", "tool.caliper");
            Sim.Bus.Publish(new ToolPickRequested { targetId = "env.tool_rack.slot_6", value = 6, time = 0f });
            yield return null;
            StringAssert.Contains("「游標卡尺」，在工具袋", Sim.State.Get("ui.toast"), "拿錯工具提示");
            StringAssert.DoesNotContain("第 5 格", Sim.State.Get("ui.toast"), "工具袋不講格號（terry：用外型分）");
            Sim.State.Set("hint.sub_tool", "");

            var st = Object.FindObjectOfType<XrStations>();
            Sim.State.Set("hint.sub_text", "測試小動作"); Sim.State.Set("hint.sub_stand", "");
            st.Focus();
            StringAssert.Contains("測試小動作", Sim.State.Get("ui.toast"), "已到站也有反應");
        }

        /// <summary>terry 裁定：拿在手上的驗電桿和架上一樣短。</summary>
        [UnityTest]
        public IEnumerator HeldPole_SameShortLength()
        {
            yield return Boot(new Vector3(0f, 1.6f, 0f));
            tracked = true;
            yield return WaitReady();
            Sim.State.SetBool("training.running", true);
            Sim.Bus.Publish(new ToolPickRequested { targetId = "env.tool_rack.slot_2", value = 2, time = 0f });
            yield return null; yield return null;
            var held = GameObject.Find("Held_tool.voltage_detector");
            Assert.NotNull(held);
            var rs = held.GetComponentsInChildren<Renderer>().Where(r => r.enabled).ToArray();
            var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
            Assert.Less(b.size.magnitude, 0.6f, "不再是 2.5 m：" + b.size);
            Assert.Greater(b.size.magnitude, 0.2f, "看得到：" + b.size);
        }

        /// <summary>工具列選工具袋的格子就拿得到（放回之後也拿得回來）。</summary>
        [UnityTest]
        public IEnumerator ToolBar_BagSlot_PicksTool()
        {
            yield return Boot(new Vector3(0f, 1.6f, 0f));
            tracked = true;
            yield return WaitReady();
            Sim.State.SetBool("training.running", true);
            Sim.Bus.Publish(new ActionRequested { targetId = "tool.belt", text = "hint:5", time = 0f });
            yield return null;
            Assert.AreEqual(SimIds.ToolCaliper, Sim.State.Get(SimIds.ActiveTool));
            Sim.Bus.Publish(new ToolReturnRequested { targetId = "env.tool_rack.slot_5", value = 5, time = 0f });
            yield return null;
            Assert.AreEqual("", Sim.State.Get(SimIds.ActiveTool));
            Sim.Bus.Publish(new ActionRequested { targetId = "tool.belt", text = "hint:5", time = 0f });
            yield return null;
            Assert.AreEqual(SimIds.ToolCaliper, Sim.State.Get(SimIds.ActiveTool), "放回後再拿");
        }

        /// <summary>第 13 步：拿套筒扳手點螺栓盤，把這一側脫出的螺栓收進盤子。</summary>
        [UnityTest]
        public IEnumerator SocketWrench_ClickTray_TakesOutBolt()
        {
            yield return Boot(new Vector3(0f, 1.6f, 0f));
            tracked = true;
            yield return WaitReady();
            Sim.State.SetBool("training.running", true);
            Sim.Bus.Publish(new ToolPickRequested { targetId = "env.tool_rack.slot_6", value = 6, time = 0f });
            yield return null;
            Assert.AreEqual(SimIds.ToolSocket, Sim.State.Get(SimIds.ActiveTool));
            Sim.State.Set("ip.carbon_strip_L.bolt_1.state", "Out");
            yield return null;
            // 安全規則的前提：弓頭已降下、已驗電、已接地（規則照常運作）
            Sim.State.SetFloat(SimIds.PanHeadLowerDistance, 0f);
            Sim.State.SetBool(SimIds.Grounded, true);
            Sim.State.SetBool("step.STP_SI_04_VoltageTest.done", true);
            Sim.State.SetBool("step.STP_SI_05_Grounding.done", true);
            Sim.Bus.Publish(new ActionRequested { targetId = "env.bolt_tray_L", toolId = SimIds.ToolSocket, text = "click", time = 0f });
            yield return null;
            Assert.AreEqual("InTray", Sim.State.Get("ip.carbon_strip_L.bolt_1.state"), "收進盤子");
            Assert.AreEqual("", Sim.State.Get(SimIds.ToolSocket + ".engaged"), "不會套上盤子");
        }

        /// <summary>第 6 點：拿著上鎖掛牌組按右搖桿，鎖和牌切換；高阻計等於按測試鍵；空手沒作用。</summary>
        [UnityTest]
        public IEnumerator RightStickClick_ToolSecondary()
        {
            yield return Boot(new Vector3(0f, 1.6f, 0f));
            tracked = true;
            yield return WaitReady();
            Sim.State.SetBool("training.running", true);
            int sent = 0; string text = "", target = "";
            Sim.Bus.Subscribe<ActionRequested>(e => { if (e.text == SimIds.ToolSecondaryCommand) { sent++; text = e.text; target = e.targetId; } });
            IEnumerator Click()
            {
                Sim.State.SetBool("xr.tutorial.active", false); Sim.State.Set("ui.tutorial.tool", "");   // 第一次拿工具的教學卡
                yield return null;
                XrPlayer.ScriptedFrame = new XrFrame { rightStickClick = true };
                yield return null; yield return null;
                XrPlayer.ScriptedFrame = new XrFrame();
                yield return null; yield return null;
            }
            XrPlayer.ScriptedFrame = new XrFrame();
            yield return null;
            yield return Click();
            Assert.AreEqual(0, sent, "空手沒作用");

            Sim.State.Set(SimIds.ActiveTool, "tool.lockout_tag");
            yield return null;
            string before = Sim.State.Get("tool.lockout_tag.part", "lock");
            yield return Click();
            Assert.AreEqual(1, sent);
            Assert.AreNotEqual(before, Sim.State.Get("tool.lockout_tag.part", "lock"), "鎖和牌切換");

            Sim.State.Set(SimIds.ActiveTool, "tool.megger");
            yield return null;
            yield return Click();
            Assert.AreEqual(2, sent); Assert.AreEqual("tool.megger", target);

            Sim.State.Set(SimIds.ActiveTool, "tool.caliper");
            yield return null;
            yield return Click();
            Assert.AreEqual(2, sent, "其他工具沒作用");
            XrPlayer.ScriptedFrame = null;
        }

        /// <summary>第 2 點：頭在 (0, 1.63, 0) 看 +Z，任務卡在頭前 1.0 m、眼下 0.15 m，頭轉動不跟著走，「面板叫回眼前」叫得回來。</summary>
        const string XrPanelLayoutMount = "xr.mount.lift_panel";

        /// <summary>第 18 輪：VR 記錯時，錯誤視窗在頭前方 ±30° 內，就算工具教學卡還開在別處。</summary>
        [UnityTest]
        public IEnumerator ErrorDialog_OpensInFrontOfHead()
        {
            yield return Boot(new Vector3(0f, 1.63f, 0f));
            tracked = true; headY = 1.63f;
            yield return WaitReady();
            Sim.State.SetBool("training.running", true);
            Sim.State.SetBool("xr.tutorial.active", false);
            XrPlayer.ScriptedFrame = new XrFrame();
            Sim.State.Set("ui.tutorial.tool", SimIds.ToolGroundingRod);
            for (int i = 0; i < 5; i++) yield return null;
            Rig.Head.Rotate(0f, 110f, 0f, Space.World);
            for (int i = 0; i < 3; i++) yield return null;
            Sim.Bus.Publish(new ErrorDetected { errorId = "ERR_Ground_Order", severity = Severity.Critical, blocks = true, what = "x", why = "y", fix = "z", time = 1f });
            for (int i = 0; i < 5; i++) yield return null;
            Assert.IsTrue(Sim.State.GetBool("ui.error.active"));
            var to = Vector3.ProjectOnPlane(Dialog().position - Rig.Head.position, Vector3.up);
            Assert.Less(Vector3.Angle(to, Vector3.ProjectOnPlane(Rig.Head.forward, Vector3.up)), 30f, "錯誤視窗要在眼前");
            Sim.State.Set("ui.tutorial.tool", "");
        }

        /// <summary>換新模型：工具上的互動點跟著手上模型的同名節點走（判定數值不變），卡尺量爪照讀數滑動。</summary>
        [UnityTest]
        public IEnumerator HeldTools_WidgetsOnModelNodes_CaliperJawSlides()
        {
            yield return Boot(new Vector3(0f, 1.63f, 0f));
            tracked = true; headY = 1.63f;
            yield return WaitReady();
            Sim.State.SetBool("training.running", true);
            Sim.State.SetBool("xr.tutorial.active", false);
            Sim.State.Set("training.mode", "practice");   // 教學模式只讓拿這一步要用的工具
            var anchor = Rig.HeldToolAnchor;
            int SlotOf(string tool) => Sim.State.Get("tools.list").Split(';').Select(e => e.Split('|')).Where(f => f.Length >= 2 && f[1] == tool).Select(f => int.Parse(f[0])).First();
            foreach (var (tool, nodes) in new[] { (SimIds.ToolSocket, new[] { "Socket_Mount", "Poke_Ratchet" }), (SimIds.ToolTorque, new[] { "Poke_Plus", "Poke_Minus" }), (SimIds.ToolCaliper, new[] { "FX_Jaw", "Poke_Zero" }) })
            {
                string holding = Sim.State.Get(SimIds.ActiveTool);
                if (holding.Length > 0) Sim.Bus.Publish(new ToolReturnRequested { targetId = "env.tool_rack.slot_" + SlotOf(holding), value = SlotOf(holding), time = SimClock.Now });
                for (int i = 0; i < 3; i++) yield return null;
                Sim.Bus.Publish(new ToolPickRequested { targetId = "env.tool_rack.slot_" + SlotOf(tool), value = SlotOf(tool), time = SimClock.Now });
                for (int i = 0; i < 4; i++) yield return null;
                Assert.AreEqual(tool, Sim.State.Get(SimIds.ActiveTool));
                var held = anchor.Find("Held_" + tool);
                Assert.IsNotNull(held, tool + " 手上有模型");
                foreach (var n in nodes)
                {
                    var node = held.GetComponentsInChildren<Transform>(true).First(t => t.name == n);
                    var widget = anchor.Cast<Transform>().First(t => t.name == n);
                    Assert.Less(Vector3.Distance(node.position, widget.position), 0.001f, tool + " 的 " + n + " 對在模型上");
                }
            }
            var jaw = anchor.Find("Held_" + SimIds.ToolCaliper).GetComponentsInChildren<Transform>(true).First(t => t.name == "FX_Jaw");
            Sim.State.SetFloat(SimIds.ToolCaliper + ".jaw", 0f);
            yield return null; yield return null;
            var closed = jaw.localPosition;
            Sim.State.SetFloat(SimIds.ToolCaliper + ".jaw", 40f);
            yield return null; yield return null;
            Assert.AreEqual(0.04f, jaw.localPosition.x - closed.x, 0.0015f, "量爪照讀數滑 40 mm");
            Sim.State.SetFloat(SimIds.ToolCaliper + ".jaw", 0f);
        }

        /// <summary>terry 試玩：拿起工具不跳說明，指到看一行，左扳機開關詳細用法。</summary>
        [UnityTest]
        public IEnumerator ToolHelp_NotAuto_SummaryOnPoint_LeftTriggerTogglesDetail()
        {
            yield return Boot(new Vector3(0f, 1.63f, 0f));
            tracked = true; headY = 1.63f;
            yield return WaitReady();
            Sim.State.SetBool("training.running", true);
            Sim.State.SetBool("xr.tutorial.active", false);
            int slot = Sim.State.Get("tools.list").Split(';').Select(e => e.Split('|')).Where(f => f.Length >= 2 && f[1] == SimIds.ToolCaliper).Select(f => int.Parse(f[0])).First();
            string summary = PantographSim.UI.InfoCardText.Build(Sim.State, Sim.Registry, "env.tool_rack.slot_" + slot);
            StringAssert.Contains("卡尺", summary);
            StringAssert.DoesNotContain(slot + " ", summary, "不講格號");
            Assert.LessOrEqual(summary.Split('\n').Length, 2, "只有名稱和一行");
            StringAssert.DoesNotContain("。", summary);

            XrPlayer.ScriptedFrame = new XrFrame();
            Sim.State.Set(SimIds.ActiveTool, SimIds.ToolCaliper);
            Sim.Bus.Publish(new ToolSelected { toolId = SimIds.ToolCaliper });
            yield return null; yield return null;
            Assert.AreEqual("", Sim.State.Get("ui.tutorial.tool"), "拿起來不自動開");
            StringAssert.Contains("左手扳機", Sim.State.Get("ui.toast"), "第一次提示怎麼看");
            XrPlayer.ScriptedFrame = new XrFrame { leftTrigger = true };
            yield return null; yield return null;
            Assert.AreEqual(SimIds.ToolCaliper, Sim.State.Get("ui.tutorial.tool"), "按一下開");
            XrPlayer.ScriptedFrame = new XrFrame();
            yield return null; yield return null;
            XrPlayer.ScriptedFrame = new XrFrame { leftTrigger = true };
            yield return null; yield return null;
            Assert.AreEqual("", Sim.State.Get("ui.tutorial.tool"), "再按一下關");
            XrPlayer.ScriptedFrame = null;
            Sim.State.Set(SimIds.ActiveTool, "");
        }

        /// <summary>terry 試玩：工具袋在站點內完全不動、不放文字（用外型分），換站點才重擺。</summary>
        [UnityTest]
        public IEnumerator ToolBag_FixedInStation_NoText_MovesOnlyWithStation()
        {
            yield return Boot(new Vector3(0f, 1.63f, 0f));
            tracked = true; headY = 1.63f;
            yield return WaitReady();
            for (int i = 0; i < 6; i++) yield return null;
            Assert.IsTrue(Sim.Registry.TryGetTransform("env.tool_bag", out var bag));
            var at = bag.position;
            var rot = bag.rotation;
            Assert.AreEqual(PostureDef.Load().standEye - PostureDef.Load().toolBagBelowEye, bag.position.y - Rig.Head.parent.position.y, 1e-3f, "腰高");
            Assert.IsEmpty(bag.GetComponentsInChildren<TextMesh>(false).Select(t => t.name + "：" + t.text), "工具袋上沒有字");
            Assert.IsTrue(Sim.Registry.TryGetTransform("env.tool_rack.slot_5", out var pocket5));
            var caliper = pocket5.GetComponentsInChildren<Transform>(true).First(t => t.name.StartsWith("Model_"));
            Assert.IsTrue(caliper.gameObject.activeInHierarchy, "卡尺在袋裡看得到外型");
            Assert.IsEmpty(caliper.GetComponentsInChildren<Collider>(), "模型不擋格子");
            Sim.State.Set("rack.slot_5", "in_hand");
            yield return null;
            Assert.IsFalse(caliper.gameObject.activeInHierarchy, "拿出來就不在袋裡");
            Sim.State.Set("rack.slot_5", "on_rack");
            yield return null;
            Assert.IsTrue(caliper.gameObject.activeInHierarchy, "放回又看得到");
            Rig.Head.Rotate(0f, 90f, 0f, Space.World);
            Rig.Head.Rotate(50f, 0f, 0f, Space.Self);
            Rig.Head.position += new Vector3(0.3f, -0.4f, 0.2f);
            for (int i = 0; i < 40; i++) yield return null;
            Assert.Less(Vector3.Distance(at, bag.position), 1e-4f, "轉頭、低頭、走動都不動");
            Assert.Less(Quaternion.Angle(rot, bag.rotation), 0.01f);
            Sim.State.Set("xr.point", "tp.roof.inner");
            for (int i = 0; i < 6; i++) yield return null;
            Assert.Greater(Vector3.Distance(at, bag.position), 0.05f, "換站點才重擺");
        }

        /// <summary>第 9 步卡關：VR 三點量完讀數都在作業單上並自動送出，不用另外按。</summary>
        [UnityTest]
        public IEnumerator Measure_ThreePoints_AutoFilled_AndSubmitted()
        {
            yield return Boot(new Vector3(0f, 1.63f, 0f));
            tracked = true; headY = 1.63f;
            yield return WaitReady();
            Sim.State.SetBool("training.running", true);
            var values = new[] { ("left", 3.42f), ("mid", 2.82f), ("right", 3.12f) };
            foreach (var (point, value) in values)
            {
                Sim.Bus.Publish(new MeasurementTaken { targetId = "ip.carbon_strip_L.measure_" + point, value = value });
                for (int i = 0; i < 3; i++) yield return null;
                Assert.AreEqual(value, Sim.State.GetFloat("workorder.reading.L." + point), 1e-3f, point + " 不會被下一次蓋掉");
            }
            Assert.IsTrue(Sim.State.GetBool("workorder.reading.L.submitted"), "三點都有就送出");
            Assert.IsFalse(Sim.State.GetBool("workorder.reading.R.submitted"));
        }

        /// <summary>terry 試玩：工具說明是工具旁邊的小視窗，跟著手走（傳送到別站也一樣）、不擋操作，工具收起就關，不留在原地。</summary>
        [UnityTest]
        public IEnumerator ToolCard_StaysBesideHand_ClosesWhenToolPutBack()
        {
            yield return Boot(new Vector3(0f, 1.63f, 0f));
            tracked = true; headY = 1.63f;
            yield return WaitReady();
            Sim.State.SetBool("training.running", true);
            Sim.State.SetBool("xr.tutorial.active", false);
            XrPlayer.ScriptedFrame = new XrFrame();
            var card = GameObject.Find("XR_ToolCard");
            Assert.IsNotNull(card, "工具說明有自己的小視窗");
            Rig.RightHand.position = Rig.Head.position + Rig.Head.forward * 0.4f + Vector3.down * 0.4f;
            Sim.State.Set("ui.tutorial.title", "卡尺");
            Sim.State.Set("ui.tutorial.pages", "用途\u001f量厚度\u001e歸零\u001f按 ZERO");
            Sim.State.Set("ui.tutorial.tool", SimIds.ToolCaliper);
            for (int i = 0; i < 3; i++) yield return null;
            var dim = card.transform.Find("Tutorial_Dim");
            Assert.IsTrue(dim != null && dim.gameObject.activeInHierarchy, "小視窗打開");
            Assert.Less(Vector3.Distance(card.transform.position, Rig.RightHand.position), 0.4f, "在工具旁邊");
            Assert.Greater(Vector3.Dot(card.transform.forward, (card.transform.position - Rig.Head.position).normalized), 0.95f, "面向使用者");
            StringAssert.Contains("按 ZERO", string.Join("", dim.GetComponentsInChildren<UnityEngine.UI.Text>().Select(t => t.text)), "全部頁面都看得到");
            var button = dim.GetComponentsInChildren<UnityEngine.UI.Button>(false);
            Assert.AreEqual(0, button.Length, "工具在右手，射線點不到旁邊的按鈕，所以不放按鈕");

            Rig.transform.position += new Vector3(3f, 0.5f, -2f);   // 傳送到車頂
            for (int i = 0; i < 3; i++) yield return null;
            Assert.Less(Vector3.Distance(card.transform.position, Rig.RightHand.position), 0.4f, "傳送之後還在工具旁邊");

            Sim.Bus.Publish(new ToolSelected { toolId = "" });
            for (int i = 0; i < 3; i++) yield return null;
            Assert.AreEqual("", Sim.State.Get("ui.tutorial.tool"), "工具收起就關");
            Assert.IsTrue(Sim.State.GetBool(SimIds.ToolCaliper + ".tutorial_seen"), "算看過");
            Assert.IsFalse(dim.gameObject.activeInHierarchy);
            XrPlayer.ScriptedFrame = null;
        }

        /// <summary>第 17 輪：從人走得到的位置（走道最靠弓處、接地站點），手在 1.23 m，射線到掛點不被擋；線條不停在走動阻擋體上。</summary>
        [UnityTest]
        public IEnumerator HoldingRod_FromWalkway_ReachesGroundClamp()
        {
            yield return Boot(new Vector3(0f, 1.63f, 0f));
            tracked = true; headY = 1.63f;
            yield return WaitReady();
            Sim.State.SetBool("training.running", true);
            Sim.State.SetBool("xr.tutorial.active", false);
            XrPlayer.ScriptedFrame = new XrFrame();
            yield return null;
            Sim.Bus.Publish(new ToolPickRequested { targetId = "env.tool_rack.slot_3", value = 3 });
            for (int i = 0; i < 20; i++) yield return null;
            Sim.State.Set("ui.tutorial.tool", "");
            Assert.AreEqual(0, Object.FindObjectOfType<UnityEngine.XR.Interaction.Toolkit.Interactors.XRRayInteractor>(true).raycastMask.value & LayerMask.GetMask(SceneLayers.LocomotionBlocker), "線條不停在走動阻擋體");
            Assert.IsTrue(Sim.Registry.TryGetPosition(SimIds.GroundClamp, out var clamp));
            var ground = Object.FindObjectsOfType<XrTeleportPoint>(true).First(p => p.PointId == "tp.platform.ground").transform.position;
            foreach (var hand in new[] { new Vector3(-1.565f, 1.23f, -0.565f), ground + new Vector3(0.3f, 1.23f, -0.2f) })
            {
                Rig.LeftHand.position = hand + Vector3.up * 3f;
                Rig.RightHand.SetPositionAndRotation(hand, Quaternion.LookRotation(clamp - hand));
                for (int i = 0; i < 5; i++) yield return null;
                string hovered = Sim.State.Get("ui.hover_id");
                Assert.AreEqual(SimIds.GroundClamp, SimIds.RayTarget(Sim.State, SimIds.ToolGroundingRod, hovered, clamp), "從 " + hand + " 打到 " + hovered);
            }
        }

        /// <summary>第 16 輪：手持接地棒。組長紀錄裡的水平射線從弓頭上方飛過（弓頭比手低 0.6 m）；往下指弓頭任一處，點擊算掛點。</summary>
        [UnityTest]
        public IEnumerator HoldingRod_RayAtPanHead_ClicksGroundClamp()
        {
            yield return Boot(new Vector3(0f, 1.63f, 0f));
            tracked = true; headY = 1.63f;
            yield return WaitReady();
            Sim.State.SetBool("training.running", true);
            Sim.State.SetBool("xr.tutorial.active", false);
            XrPlayer.ScriptedFrame = new XrFrame();
            yield return null;
            Sim.Bus.Publish(new ToolPickRequested { targetId = "env.tool_rack.slot_3", value = 3 });
            yield return null; yield return null;
            Sim.State.Set("ui.tutorial.tool", "");
            Assert.AreEqual(SimIds.ToolGroundingRod, Sim.State.Get(SimIds.ActiveTool));
            var hand = new Vector3(-1.55f, 1.23f, -0.51f);   // 紀錄 20261105_184055 t=600 的右手位置
            Rig.LeftHand.position = hand + Vector3.up * 3f;
            Rig.RightHand.SetPositionAndRotation(hand, Quaternion.LookRotation(new Vector3(0.08f, -0.01f, 1f)));
            for (int i = 0; i < 5; i++) yield return null;
            Assert.AreEqual("", Sim.State.Get("ui.hover_id"), "水平的射線本來就打不到弓頭");
            Assert.IsFalse(PointerState.OverUi, "不是介面擋住");
            Assert.IsTrue(Sim.Registry.TryGetPosition(SimIds.PanHead, out var pan));
            Rig.RightHand.SetPositionAndRotation(hand, Quaternion.LookRotation(pan - hand));
            for (int i = 0; i < 5; i++) yield return null;
            string hovered = Sim.State.Get("ui.hover_id");
            Assert.AreNotEqual("", hovered, "往下指要 hover 到弓頭");
            Assert.AreEqual(SimIds.GroundClamp, SimIds.RayTarget(Sim.State, SimIds.ToolGroundingRod, hovered, pan), "弓頭任一處都算掛點");
        }

        /// <summary>第 15 輪：站在桿架前，右手射線指著 3 號掛位那一帶按握把，要送出 ToolPickRequested（打到桿子或後面的掛架都算）。</summary>
        [UnityTest]
        public IEnumerator PoleRack_RayGrip_PicksGroundingRod()
        {
            yield return Boot(new Vector3(0f, 1.63f, 0f));
            tracked = true; headY = 1.63f;
            yield return WaitReady();
            Sim.State.SetBool("training.running", true);
            Sim.State.SetBool("xr.tutorial.active", false);
            XrPlayer.ScriptedFrame = new XrFrame();
            yield return null;
            Assert.IsTrue(Sim.Registry.TryGetPosition("env.tool_rack.slot_3", out var slot));
            int picked = 0;
            Sim.Bus.Subscribe<ToolPickRequested>(e => picked = (int)e.value);
            var from = slot + Vector3.right * 1.2f + Vector3.up * 0.1f;
            Rig.RightHand.SetPositionAndRotation(from, Quaternion.LookRotation(slot - from));
            Rig.LeftHand.position = from + Vector3.up * 3f;
            for (int i = 0; i < 5; i++) yield return null;
            XrPlayer.ScriptedFrame = new XrFrame { rightGrip = true };
            yield return null; yield return null;
            XrPlayer.ScriptedFrame = new XrFrame();
            yield return null;
            Assert.AreEqual(3, picked, "握把要拿到 3 號");
        }

        /// <summary>第 14 輪：射線按住 ▼ 持續 1 秒要一直是 Down，放開 Stop（XRUIInputModule 送的就是這兩個事件）。</summary>
        [UnityTest]
        public IEnumerator LiftButton_HoldOneSecond_Down_ReleaseStops()
        {
            yield return Boot(new Vector3(0f, 1.63f, 0f));
            tracked = true; headY = 1.63f;
            yield return WaitReady();
            Sim.State.Set("procedure.current", "STP_SI_01_ConfirmLowered");   // 升降面板在降弓那一步才顯示
            Sim.State.SetBool("training.running", true);
            for (int i = 0; i < 5; i++) yield return null;
            // terry 2026-11-17：VR 不再顯示浮空升降面板；▼ 是升降盒上的實體按鈕（LiftHoldButton），射線指著按住扳機＝降，放開就停
            var panelButton = Object.FindObjectsOfType<UnityEngine.UI.Button>(true).First(b => b.GetComponentInChildren<UnityEngine.UI.Text>(true)?.text.Contains("下降（按住）") ?? false);
            Assert.IsFalse(panelButton.gameObject.activeInHierarchy, "VR 不顯示舊的浮空升降面板");
            var go = new GameObject("Btn_Down_Test");
            var hold = go.AddComponent<PantographSim.Worksite.LiftHoldButton>(); hold.Configure("ip.lift_box.down", "降弓 ▼（按住）"); hold.SetCommand("Down");
            for (int i = 0; i < 2; i++) yield return null;
            Sim.State.Set("ui.hover_id", hold.Id);   // 射線指著 ▼
            PointerState.XrTriggerHeld = true;
            yield return null; yield return null;
            Assert.AreEqual("Down", Sim.State.Get(SimIds.LiftCmd), "按下就 Down");
            yield return new WaitForSecondsRealtime(1f);
            Assert.AreEqual("Down", Sim.State.Get(SimIds.LiftCmd), "按住 1 秒要持續 Down");
            PointerState.XrTriggerHeld = false;
            yield return null; yield return null;
            Assert.AreEqual("Stop", Sim.State.Get(SimIds.LiftCmd), "放開就停");
            Object.Destroy(go);
        }

        /// <summary>terry 2026-11-05：選好模式後開場面板都要消失，包含任務卡背後的深色底板和把手；之後跳出來的對話框還是有底板。</summary>
        [UnityTest]
        public IEnumerator StartPanels_GoneAfterModeChosen()
        {
            yield return Boot(new Vector3(0f, 1.63f, 0f));
            tracked = true;
            yield return WaitReady();
            Sim.State.SetBool("xr.tutorial.active", false);
            Sim.State.SetBool("xr.tutorial.done", true);
            for (int i = 0; i < 5; i++) yield return null;
            var plate = Dialog().Find("BackPlate");
            var handle = GameObject.Find("UI_PanelHandle_dialog");
            Assert.IsNotNull(plate); Assert.IsNotNull(handle);
            Assert.IsTrue(plate.gameObject.activeSelf, "任務卡開著要有底板");
            Assert.IsTrue(Dialog().Find("TaskCard_Dim").gameObject.activeSelf, "任務卡開著");
            Sim.Bus.Publish(new StepStarted { title = "降弓並確認", index = 1, total = 25, side = "" });
            Sim.State.SetBool("training.running", true);
            yield return new WaitForSecondsRealtime(3.2f);   // 短暫提示本來就停 3 秒
            Assert.IsTrue(Sim.Registry.TryGetTransform("xr.panel.board", out var board));
            Assert.IsTrue(board.Find("StepPanel").gameObject.activeSelf, "提示板要有內容");
            Assert.IsFalse(Layout.faceWorkOnStart, "terry：開始時不要把人轉過去");
            var lift = GameObject.Find("LiftPanelMount").transform.position;
            Assert.Greater(Vector3.Dot(Vector3.ProjectOnPlane(board.position - Rig.Head.position, Vector3.up), Vector3.ProjectOnPlane(lift - Rig.Head.position, Vector3.up)), 0f, "提示板在升降盒那一側，人自己轉身");
            foreach (Transform c in Dialog())
                if (c.name != "BackPlate") Assert.IsFalse(c.gameObject.activeSelf, c.name + "：開始後不能留著");
            Assert.IsFalse(plate.gameObject.activeSelf, "底板收掉");
            Assert.IsFalse(handle.activeSelf, "把手收掉");

            Sim.State.SetBool("xr.help_open", true);   // 之後要看再叫：Y
            for (int i = 0; i < 5; i++) yield return null;
            Assert.IsTrue(plate.gameObject.activeSelf, "叫出說明時底板回來");
            Sim.State.SetBool("xr.help_open", false);
        }

        [UnityTest]
        public IEnumerator TaskCard_FrontOfHead_Fixed_Recalled()
        {
            yield return Boot(new Vector3(0f, 1.63f, 0f));
            tracked = true;
            yield return WaitReady();
            for (int i = 0; i < 5; i++) yield return null;
            Assert.IsTrue(Sim.Registry.TryGetTransform("xr.panel.dialog", out var card));
            Assert.AreEqual(1f, Flat(card.position, Rig.Head.position), 0.02f, "頭前 1.0 m");
            Assert.AreEqual(Rig.Head.position.y - 0.15f, card.position.y, 0.02f, "眼下 0.15 m");
            var lift = Sim.Registry.TryGetTransform("xr.mount.lift_panel", out var mount) ? mount.position : GameObject.Find("LiftPanelMount").transform.position;
            var head = Rig.Head.position;
            Assert.Less(Vector3.Dot(Vector3.ProjectOnPlane(card.position - head, Vector3.up), Vector3.ProjectOnPlane(lift - head, Vector3.up)), 0f, "在升降盒對面");
            Assert.Greater(Vector3.Dot(card.forward, Vector3.ProjectOnPlane(card.position - head, Vector3.up).normalized), 0.9f, "正面朝學員");
            var at = card.position;
            Rig.Head.Rotate(0f, 90f, 0f, Space.World);
            for (int i = 0; i < 5; i++) yield return null;
            Assert.Less((card.position - at).magnitude, 1e-3f, "不跟著視線走");
            Object.FindObjectOfType<XrPanels>().Recall();
            Assert.Less((card.position - at).magnitude, 1e-3f, "面板回到眼前不搬開始介面");
            // 控制器教學結束、換成任務卡：也不搬
            Sim.State.SetBool("xr.tutorial.active", false);
            yield return null;
            Sim.State.SetBool("xr.tutorial.done", true);
            for (int i = 0; i < 5; i++) yield return null;
            Assert.IsTrue(card.Find("TaskCard_Dim").gameObject.activeSelf, "任務卡開著");
            Assert.Less((card.position - at).magnitude, 1e-3f, "教學換任務卡不搬開始介面");
        }

        [UnityTest]
        public IEnumerator HeadOffCentre_StillLandsOnStation()
        {
            yield return Boot(new Vector3(0.8f, 1.6f, 0.5f));
            tracked = true;
            yield return WaitReady();
            Assert.Less(Flat(Rig.Head.position, Point("tp.platform.lift")), 0.05f, "扣掉頭離房間中心的偏移");
        }

        [UnityTest]
        public IEnumerator StartStationFromData()
        {
            yield return Boot(new Vector3(0f, 1.6f, 0f), "tp.platform.rack");
            tracked = true;
            yield return WaitReady();
            Assert.AreEqual("tp.platform.rack", Sim.State.Get("xr.point"));
            Assert.Less(Flat(Rig.Head.position, Point("tp.platform.rack")), 0.05f);
        }

        [UnityTest]
        public IEnumerator Timeout_UsesFallbackHeight_WithWarning_ThenReplacesWhenTrackingArrives()
        {
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("頭盔追蹤沒有生效"));
            yield return Boot(Vector3.zero);
            yield return WaitReady();   // 等滿 startupTimeoutSec
            for (int i = 0; i < 5; i++) yield return null;   // 開場教學的對話框打開之後才擺回預設眼高
            var floor = Point("tp.platform.lift").y;
            Assert.AreEqual(floor + PostureDef.Load().standEye - Layout.taskCardBelowEye, Dialog().position.y, 0.05f, "用預設眼高擺");

            Rig.Head.localPosition = new Vector3(0.5f, 1.7f, 0f); headY = 1.7f; tracked = true;
            for (int i = 0; i < 5; i++) yield return null;
            Assert.Less(Flat(Rig.Head.position, Point("tp.platform.lift")), 0.05f, "追蹤回來後重新擺人");
            Assert.AreEqual(Rig.Head.position.y - Layout.taskCardBelowEye, Dialog().position.y, 0.05f, "追蹤回來後重新擺任務卡");
        }
    }
}
