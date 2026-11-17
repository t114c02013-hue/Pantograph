using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PantographSim.Core;
using PantographSim.Data;
using PantographSim.Parts.CarbonStrip;
using PantographSim.Tools;
using PantographSim.Worksite;
using PantographSim.XR;
using UnityEditor;
using UnityEngine;

namespace PantographSim.Tests
{
    /// <summary>terry 2026-11-17 頭盔試玩（Movie_035）六點：升降盒實體按鈕、卡尺只亮要量的點、車頂頭部邊界、套筒扳手扳機套上＋握把轉、地面直接傳到平台、滑板翻面。</summary>
    public class Playtest20261117Tests
    {
        static RoofSceneDef Roof => AssetDatabase.LoadAssetAtPath<RoofSceneDef>("Assets/_Project/Modules/Worksite/Data/RoofSceneDef.asset");

        [Test]
        public void Flip_OneTwistAndBack_FlipsOnce_TwistAgain_FlipsAgain()   // 第 6 點：錄影裡一轉一回送兩次 rotate180，翻過去又翻回來
        {
            bool armed = true; int flips = 0;
            foreach (var roll in new[] { 0f, 40f, 95f, 120f, 60f, 30f, 0f, 100f, 20f })
                if (ToolWidgetLogic.FlipTwist(0f, roll, ref armed)) flips++;
            Assert.AreEqual(2, flips, "轉過 90° 翻一次、轉回 45° 內不翻回去；再轉一次再翻一次");
            armed = true; flips = 0;
            foreach (var roll in new[] { 0f, 100f, 70f, 100f, 80f }) if (ToolWidgetLogic.FlipTwist(0f, roll, ref armed)) flips++;
            Assert.AreEqual(1, flips, "沒轉回 45° 內就不會再翻");
        }

        [Test]
        public void Flip_AButton_WhenCarrying()   // 第 6 點：拿著滑板按 A＝翻面（按鍵表「拿著零件」情境，Y 說明卡會列出）
        {
            var ctx = new XrContext { carrying = true };
            Assert.AreEqual(InputBindingTable.Carrying, ctx.BindingContext);
            var t = InputBindingTable.CreateDefault();
            Assert.IsTrue(t.Enabled(InputBindingTable.Carrying, "A"));
            StringAssert.Contains("翻面", t.Find(InputBindingTable.Carrying, "A").labelKey);
            Assert.IsFalse(t.Enabled(InputBindingTable.Empty, "A"), "空手時 A 照舊不作用");
            var m = new XRInputMapper(new XrBindingTable { buttons = new[] { new XrBindingTable.Button { button = "A", command = "ResetTool" } } }, t);
            Assert.AreEqual("ResetTool", m.Map(new XrFrame { a = true }, ctx, 0f).Single().command, "拿著滑板按 A 有送指令（XrPlayer 轉成翻面）");
        }

        [Test]
        public void SocketWrench_TriggerFits_GripTurns()   // 第 4 點
        {
            Assert.AreEqual(0f, SocketWrenchTool.XrTurnDegrees(true, false, 1f), "只按扳機不轉（扳機只負責套上）");
            Assert.AreEqual(SocketWrenchTool.XrDegreesPerSecond, SocketWrenchTool.XrTurnDegrees(true, true, 1f), "按住握把每秒轉 90°");
            Assert.AreEqual(0f, SocketWrenchTool.XrTurnDegrees(false, true, 1f), "桌機不看握把");
            const string bolt = "ip.carbon_strip_L.bolt_1";
            Assert.IsTrue(XrPlayer.GripTurnsWrench(SimIds.ToolSocket, bolt, bolt), "套上、指著那支螺栓：握把＝轉");
            Assert.IsFalse(XrPlayer.GripTurnsWrench(SimIds.ToolSocket, bolt, "env.tool_rack.slot_6"), "指著工具袋：握把照舊放回工具");
            Assert.IsFalse(XrPlayer.GripTurnsWrench(SimIds.ToolSocket, "", bolt), "還沒套上：握把照舊");
            Assert.IsFalse(XrPlayer.GripTurnsWrench(SimIds.ToolTorque, bolt, bolt), "扭力扳手不變");
            StringAssert.Contains("按住＝轉", InputBindingTable.CreateDefault().Find(InputBindingTable.ToolPrefix + SimIds.ToolSocket, "RightGrip").labelKey, "Y 說明卡：握把＝轉");
            StringAssert.Contains("套上", InputBindingTable.CreateDefault().Find(InputBindingTable.ToolPrefix + SimIds.ToolSocket, "RightTrigger").labelKey, "Y 說明卡：扳機＝套上");
        }

        [Test]
        public void Caliper_OnlyCurrentPointActive()   // 第 2 點
        {
            var s = new SimState(new EventBus());
            s.Set("hint.sub_target", "ip.carbon_strip_L.measure_mid");
            Assert.IsTrue(SimIds.MeasurePointActive(s, "ip.carbon_strip_L.measure_mid"));
            Assert.IsFalse(SimIds.MeasurePointActive(s, "ip.carbon_strip_L.measure_left"));
            s.Set(SimIds.ActiveTool, SimIds.ToolCaliper);
            Assert.IsFalse(SimIds.RayIgnores(s, "ip.carbon_strip_L.measure_mid"), "要量的點收射線");
            Assert.IsTrue(SimIds.RayIgnores(s, "ip.carbon_strip_L.measure_right"), "其他點不收射線");
        }

        [Test]
        public void Scene_MeasurePoints_Gated_LiftButtons_Wired()   // 第 1、2 點（場景）
        {
            StationTests.WithScene(scene =>
            {
                var all = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)).ToList();
                var points = all.Where(t => t.name.StartsWith("measure_")).ToList();
                Assert.AreEqual(6, points.Count, "兩條滑板各 3 點");
                foreach (var p in points)
                {
                    var gate = p.GetComponent<MeasurePointGate>();
                    Assert.IsNotNull(gate, p.name + " 有 MeasurePointGate");
                    gate.Apply(false);
                    Assert.IsFalse(p.GetComponent<Renderer>().enabled || p.GetComponent<Collider>().enabled, "不是要量的點：不顯示、不收射線");
                    gate.Apply(true);
                    Assert.IsTrue(p.GetComponent<Renderer>().enabled && p.GetComponent<Collider>().enabled, "要量的點：亮黃光、可量");
                }
                foreach (var (node, cmd) in new[] { ("Btn_Up", "Up"), ("Btn_Down", "Down") })
                {
                    var b = all.First(t => t.name == node && t.parent != null && t.parent.name == "LiftControlBox");
                    var hold = b.GetComponent<LiftHoldButton>();
                    Assert.IsNotNull(hold, node + " 是可以按的實體按鈕");
                    Assert.AreEqual(cmd, hold.Command);
                    Assert.IsNotNull(b.GetComponent<Collider>(), node + " 有碰撞體給射線打");
                    Assert.IsNotNull(b.GetComponent<PressFollow>(), node + " 仍會陷下去");
                }
                Assert.IsTrue(LiftHoldButton.Pressing(true, true, "ip.lift_box.down", "ip.lift_box.down"));
                Assert.IsFalse(LiftHoldButton.Pressing(true, true, "ip.lift_box.up", "ip.lift_box.down"), "射線移開就停");
                Assert.IsFalse(LiftHoldButton.Pressing(true, false, "ip.lift_box.down", "ip.lift_box.down"), "放開扳機就停");
                Assert.IsFalse(LiftHoldButton.Pressing(false, true, "ip.lift_box.down", "ip.lift_box.down"), "桌機用畫面上的控制器");
            });
        }

        [Test]
        public void RoofHeadBoundary_LetsHeadOverLoweredPanHead_EdgesStillLimit()   // 第 3 點
        {
            var def = AssetDatabase.LoadAssetAtPath<BoundaryDef>("Assets/_Project/Modules/XR/Resources/BoundaryDef.asset");
            Assert.IsNotEmpty(def.roofHeadRects);
            bool inside(Vector2 p) => def.open.Any(r => r.Contains(p));
            Assert.IsTrue(inside(new Vector2(0f, 0.18f)), "頭可以伸到降下的滑板正上方（錄影裡卡在 Z −0.49）");
            Assert.IsTrue(inside(new Vector2(0f, -0.2f)), "站點前方");
            Assert.IsTrue(def.roofHeadRects.All(r => r.xMin >= -Roof.roofBaseWalkHalfWidth - 0.01f && r.xMax <= Roof.roofBaseWalkHalfWidth + 0.01f), "車頂頭部範圍沒有超出車頂可走寬度（車頂邊照舊）");
        }

        [Test]
        public void Teleport_FromGround_ReachesSpareShelfStation_NearUnchanged()   // 第 5 點
        {
            StationTests.WithScene(scene =>
            {
                Physics.SyncTransforms();
                var pts = Object.FindObjectsOfType<XrTeleportPoint>(true).Where(p => p.gameObject.scene == scene).ToList();
                var tel = Object.FindObjectsOfType<XrTeleport>(true).First(t => t.gameObject.scene == scene);
                var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                float near = (float)typeof(XrTeleport).GetField("launchSpeed", bf).GetValue(tel), far = (float)typeof(XrTeleport).GetField("farLaunchSpeed", bf).GetValue(tel), snap = (float)typeof(XrTeleport).GetField("snapRadius", bf).GetValue(tel);
                bool Reaches(string fromId, string toId, float[] speeds)
                {
                    var from = pts.First(p => p.PointId == fromId).transform.position; var to = pts.First(p => p.PointId == toId);
                    var hand = from + Vector3.up * 1.2f; var flat = to.transform.position - hand; flat.y = 0f; flat.Normalize();
                    for (float yaw = -20f; yaw <= 20f; yaw += 4f)
                        for (float pitch = -45f; pitch <= 75f; pitch += 3f)
                        {
                            var dir = Quaternion.AngleAxis(yaw, Vector3.up) * (Quaternion.AngleAxis(-pitch, Vector3.Cross(Vector3.up, flat)) * flat);
                            if (XrTeleport.Aim(pts, hand, dir, from.y, speeds, snap, new List<Vector3>()) == to) return true;
                        }
                    return false;
                }
                foreach (var ground in new[] { "tp.maint.box_w", "tp.stand.w", "tp.stand.s", "tp.stand.rig_w" })
                {
                    Assert.IsFalse(Reaches(ground, "tp.platform.scrap", new[] { near }), ground + "：原本傳不到備品區（錄影裡要先傳到別的站）");
                    Assert.IsTrue(Reaches(ground, "tp.platform.scrap", new[] { near, far }), ground + "：現在可以直接傳到備品區 tp.platform.scrap");
                }
                foreach (var (a, b) in new[] { ("tp.platform.anchor", "tp.roof.base_e.n"), ("tp.roof.base_e", "tp.platform.lift"), ("tp.stand.n", "tp.stand.e") })
                    Assert.IsTrue(Reaches(a, b, new[] { near, far }), $"{a} → {b}：原本傳得到的照樣傳得到");
            });
        }
    }
}
