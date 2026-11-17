using PantographSim.Core;
using UnityEngine;

namespace PantographSim.Parts.CarbonStrip
{
    /// <summary>
    /// terry 2026-11-17：滑板量測點（ip.carbon_strip_&lt;側&gt;.measure_&lt;點&gt;）只有「目前這個小動作要量的那一點」顯示成亮黃色、能被點到與卡尺吸附；
    /// 其他點隱藏、碰撞體關掉，學員只看到確切要量的位置。判斷看 hint.sub_target（SimIds.MeasurePointActive）。
    /// </summary>
    public class MeasurePointGate : MonoBehaviour
    {
        static readonly Color Glow = new Color(1f, 0.85f, 0.1f);
        Renderer rend;
        Collider col;
        ISimObject point;
        MaterialPropertyBlock block;
        bool? shown;

        void Awake() => Bind();

        void Bind()
        {
            if (block != null) return;
            rend = GetComponent<Renderer>(); col = GetComponent<Collider>(); point = GetComponent<ISimObject>();
            block = new MaterialPropertyBlock();
        }

        void Update()
        {
            var s = Sim.State;
            if (s == null || point == null) return;
            Apply(SimIds.MeasurePointActive(s, point.Id));
        }

        /// <summary>顯示（亮黃）或隱藏這一點。</summary>
        public void Apply(bool on)
        {
            Bind();
            if (shown == on) return;
            shown = on;
            if (rend != null)
            {
                rend.enabled = on;
                rend.GetPropertyBlock(block);
                block.SetColor("_Color", Glow); block.SetColor("_BaseColor", Glow); block.SetColor("_EmissionColor", Glow * 1.5f);
                rend.SetPropertyBlock(block);
            }
            if (col != null) col.enabled = on;
        }
    }
}
