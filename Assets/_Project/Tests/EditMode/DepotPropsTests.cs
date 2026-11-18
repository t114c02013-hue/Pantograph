using System.Linq;
using System.Reflection;
using NUnit.Framework;
using PantographSim.Core;
using PantographSim.Worksite;
using UnityEngine;

namespace PantographSim.Tests
{
    /// <summary>RA-29：建模師 A 的 7 個平台設備／外接電源 FBX（gen_depot_props v1.0）接進場景：節點對接、元件掛對地方；隔離燈號換模型後 84A 照樣對。</summary>
    public class DepotPropsTests
    {
        static Transform Find(UnityEngine.SceneManagement.Scene scene, string name, string parent = null) =>
            scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true)).FirstOrDefault(t => t.name == name && (parent == null || (t.parent != null && t.parent.name == parent)));

        [Test]
        public void Scene_SevenFbx_NodesWired()
        {
            StationTests.WithScene(scene =>
            {
                foreach (var root in new[] { "LiftControlBox", "IsolationStatusLight", "LotoBoard", "PlatformShelf", "ShorePowerBox", "ShorePlug", "ShoreSocket" })
                    Assert.IsNotNull(Find(scene, root), root + " 在場景裡");
                foreach (var b in new[] { "Btn_Up", "Btn_Down" })
                    Assert.IsNotNull(Find(scene, b, "LiftControlBox")?.GetComponent<PressFollow>(), b + " 掛 PressFollow");
                var lamp = Find(scene, "PanIndicator", "LiftControlBox").GetComponent<ControlPanelLamp>();
                Assert.IsNotNull(lamp, "弓位燈 ControlPanelLamp 掛在 FBX 的 PanIndicator");
                Assert.AreEqual("PanIndicator_Lens", ((Renderer)typeof(ControlPanelLamp).GetField("lamp", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(lamp)).name);
                Assert.IsNotNull(Find(scene, "PanIndicator_Lens").GetComponent<LampLight>(), "點光源掛在燈罩上（LampLight.SetOn 找得到）");
                Assert.IsNotNull(Find(scene, "Switch_Supply", "ShorePowerBox").GetComponent<CabSwitch>(), "供電開關＝FBX 的 Switch_Supply");
                Assert.IsNotNull(Find(scene, "ShorePlug").GetComponent<ShorePlug>());
                for (int i = 1; i <= 4; i++) Assert.IsNotNull(Find(scene, "Tag_" + i)?.GetComponent<TextMesh>(), $"掛牌 {i} 有字");
                for (int i = 1; i <= 6; i++) Assert.AreEqual(i <= 4, Find(scene, "Label_Slot_" + i, "LotoBoard").GetComponentInChildren<TextMesh>() != null, $"名牌 {i}：1～4 有簡稱、5、6 留空");
                Assert.IsFalse(Find(scene, "BoltTray_Square_L").gameObject.activeSelf, "方盤沿用現有外觀，FBX 的方盤隱藏");
                Assert.AreEqual("PartsTray", Find(scene, "PartsTray_Model").parent.name, "零件盒外觀搬到互動物件下");
            });
        }

        [Test]
        public void LiftBox_Raised060_LampInBand_DoesNotBlockPanHeadSight()   // RA-30：盒子加高到 0.60 m（按鈕不動、燈 ~1.46）；站在 tp.platform.lift 看降弓／升弓的滑板頂與弓頭近端不被盒子擋
        {
            StationTests.WithScene(scene =>
            {
                var box = Find(scene, "LiftControlBox");
                var body = box.GetComponentsInChildren<Renderer>(true).First(r => r.name == "Body").bounds;
                Assert.AreEqual(0.60f, body.size.y, 0.01f, "盒高 0.60");
                // terry 2026-11-18：按鈕放大（Ø66 mm、黃色護圈），中心改在站立手指的 1.22／1.10 m，中心距 0.12 m
                Assert.AreEqual(1.22f, Find(scene, "Btn_Up", "LiftControlBox").position.y, 0.01f, "▲ 高度");
                Assert.AreEqual(1.10f, Find(scene, "Btn_Down", "LiftControlBox").position.y, 0.01f, "▼ 高度");
                Assert.AreEqual(0.40f, body.size.z, 0.01f, "盒寬 0.40（配合放大的按鈕）");
                foreach (var n in new[] { "Btn_Up", "Btn_Down" }) Assert.GreaterOrEqual(Find(scene, n, "LiftControlBox").GetComponent<Collider>().bounds.size.y, 0.06f, n + " 碰撞框至少 6 cm（射線好指）");
                Assert.That(Find(scene, "PanIndicator", "LiftControlBox").position.y, Is.InRange(1.40f, 1.55f), "弓位燈在第 23 項範圍（1.40～1.55）");
                var eye = Find(scene, "StationAnchor_tp.platform.lift").position + Vector3.up * PantographSim.Data.PostureDef.Load().standEye;
                var mech = Object.FindObjectsOfType<PantographSim.Parts.Mechanism.PantographMechanism>(true).First(m => m.gameObject.scene == scene);
                float keep = mech.Lift;
                try
                {
                    foreach (var lift in new[] { 0f, 1f })
                    {
                        mech.SetLift(lift);
                        var head = mech.transform.Find("PAN_Head") ?? mech.transform;
                        var hb = head.GetComponentsInChildren<Renderer>(true).Select(r => r.bounds).Aggregate((a, b) => { a.Encapsulate(b); return a; });
                        foreach (var (label, p) in new[] { ("滑板頂", new Vector3(hb.center.x, hb.max.y, hb.center.z)), ("弓頭近端頂", new Vector3(hb.min.x, hb.max.y, hb.center.z)) })
                        {
                            var ray = new Ray(eye, (p - eye).normalized);
                            bool blocked = body.IntersectRay(ray, out float dist) && dist < Vector3.Distance(eye, p);
                            Assert.IsFalse(blocked, $"{(lift == 0f ? "降弓" : "升弓")} {label} 的視線被升降盒擋住");
                        }
                    }
                }
                finally { mech.SetLift(keep); }
            });
        }

        [Test]
        public void IsolationLight_FbxLenses_RedThenGreenThenRedAgain()   // terry 84A：下車頂（roof.open 關）後紅燈不會發綠光
        {
            StationTests.WithScene(scene =>
            {
                var light = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<IsolationStatusLight>(true)).Single();
                var red = Find(scene, "StatusLamp_Red_Lens").GetComponent<Renderer>(); var green = Find(scene, "StatusLamp_Green_Lens").GetComponent<Renderer>();
                var update = typeof(IsolationStatusLight).GetMethod("Update", BindingFlags.NonPublic | BindingFlags.Instance);
                var shown = typeof(IsolationStatusLight).GetField("shown", BindingFlags.NonPublic | BindingFlags.Instance);
                ServiceLocator.Clear();
                var s = new SimState(new EventBus()); ServiceLocator.Register<ISimState>(s);
                try
                {
                    bool Reddish(Renderer r) => r.sharedMaterial.color.r > r.sharedMaterial.color.g + 0.3f;
                    bool Greenish(Renderer r) => r.sharedMaterial.color.g > r.sharedMaterial.color.r + 0.3f;
                    foreach (var (open, label) in new[] { (false, "隔離未完成"), (true, "隔離完成"), (false, "下車頂後") })
                    {
                        s.SetBool(LiftControl.RoofOpenKey, open); shown.SetValue(light, null); update.Invoke(light, null);
                        Assert.AreEqual(!open, Reddish(red), label + "：紅燈亮＝紅色");
                        Assert.AreEqual(open, Greenish(green), label + "：綠燈亮＝綠色");
                        Assert.IsFalse(Greenish(red), label + "：紅燈不會發綠光");
                    }
                }
                finally { ServiceLocator.Clear(); }
            });
        }
    }
}
