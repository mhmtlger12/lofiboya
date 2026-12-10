using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace LofiBoya
{
    /// <summary>
    /// Yuvarlak mürekkep noktalarını tek bir mesh olarak çizer (yazma tahtası).
    /// Önceden her nokta ayrı bir GameObject + Image idi (1.600'e kadar); bu, her damgada ana Canvas'ı
    /// baştan kurduruyor ve "Sil" anında yüzlerce nesne yok ediyordu. Görünüm aynıdır: aynı daire
    /// dokusu, aynı boyut, aynı renk, aynı çizim sırası.
    /// Noktalar bu RectTransform'un pivot noktasına (merkez) göre yerel koordinattadır.
    /// </summary>
    public class InkDots : MaskableGraphic
    {
        readonly List<Vector2> _dots = new();

        /// <summary>Nokta çapı (kanvas birimi).</summary>
        public float DotSize = 52f;

        public int Count => _dots.Count;

        public override Texture mainTexture => UIKit.Circle.texture;

        public void Add(Vector2 p)
        {
            _dots.Add(p);
            SetVerticesDirty();
        }

        public void Clear()
        {
            if (_dots.Count == 0) return;
            _dots.Clear();
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            float h = DotSize * 0.5f;
            Color32 c = color;
            for (int i = 0; i < _dots.Count; i++)
            {
                var p = _dots[i];
                int v = vh.currentVertCount;
                vh.AddVert(new Vector3(p.x - h, p.y - h), c, new Vector4(0, 0));
                vh.AddVert(new Vector3(p.x - h, p.y + h), c, new Vector4(0, 1));
                vh.AddVert(new Vector3(p.x + h, p.y + h), c, new Vector4(1, 1));
                vh.AddVert(new Vector3(p.x + h, p.y - h), c, new Vector4(1, 0));
                vh.AddTriangle(v, v + 1, v + 2);
                vh.AddTriangle(v + 2, v + 3, v);
            }
        }
    }
}
