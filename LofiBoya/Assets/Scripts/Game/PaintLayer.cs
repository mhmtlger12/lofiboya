using System.Collections.Generic;
using UnityEngine;

namespace LofiBoya
{
    /// <summary>
    /// Boya kalemi katmanı: resmin üstünde ayrı bir RenderTexture.
    /// Damga (stamp) çizer, geri alma için anlık kopya tutar, kaydedip yükler.
    /// </summary>
    public class PaintLayer
    {
        public RenderTexture Texture { get; private set; }
        /// <summary>Şu an çizilen çizginin kapsama maskesi (r kanalı). Parmak kalkınca Texture'a işlenir.</summary>
        public RenderTexture Stroke { get; private set; }
        public int Width { get; }
        public int Height { get; }
        /// <summary>Resim pikselinden boya katmanı pikseline oran.</summary>
        public float Scale { get; }
        /// <summary>Katman her değiştiğinde artar (kayıt, son okunan hâli yeniden okumasın diye).</summary>
        public int Version { get; private set; }
        bool _dirty;
        public bool Dirty { get => _dirty; set { _dirty = value; if (value) Version++; } }

        // Geri alma kopyaları için hazır doku havuzu: her çizgide yeni 1024×1024 doku ayırmak sürücüde takılma yapıyordu.
        // Düşük RAM'li cihazlarda (<3.5 GB) hem çözünürlük hem havuz daraltılır (VRAM taşması önlenir).
        public static bool LowMemory => SystemInfo.systemMemorySize > 0 && SystemInfo.systemMemorySize < 3500;
        readonly Stack<RenderTexture> _pool = new();
        readonly int _poolMax;

        readonly Material _brush;
        readonly List<Vector4> _stamps = new(); // x, y (uv), radius uv x, radius uv y
        static readonly int IdColor = Shader.PropertyToID("_Color"), IdRegion = Shader.PropertyToID("_Region"),
            IdOpacity = Shader.PropertyToID("_Opacity"), IdHardness = Shader.PropertyToID("_Hardness"),
            IdGrainScale = Shader.PropertyToID("_GrainScale"), IdGrainAmount = Shader.PropertyToID("_GrainAmount");

        public PaintLayer(Level level, int maxSide = -1)
        {
            if (maxSide <= 0) maxSide = LowMemory ? 768 : 1024;
            _poolMax = LowMemory ? 8 : 14;
            Scale = Mathf.Min(1f, (float)maxSide / Mathf.Max(level.Width, level.Height));
            Width = Mathf.Max(1, Mathf.RoundToInt(level.Width * Scale));
            Height = Mathf.Max(1, Mathf.RoundToInt(level.Height * Scale));
            Texture = NewRT();
            Clear();
            // Çizgi maskesi yalnızca r kanalını kullanır (shader'lar .r okur): destekleniyorsa 1 bayt/piksel R8
            Stroke = new RenderTexture(Width, Height, 0, StrokeFormat, RenderTextureReadWrite.Linear)
            {
                wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, useMipMap = false, name = "StrokeLayer"
            };
            Stroke.Create();
            ClearTo(Stroke);
            // ilk çizgiler havuzdan beslensin; geri kalanı boşta (çizilmezken) karede bir tane ayrılır
            for (int i = 0; i < SpareSnapshots; i++) { _pool.Push(NewRT()); _made++; }

            _brush = new Material(Resources.Load<Shader>("Shaders/BrushStamp"));
            _brush.SetTexture("_RegionTex", level.Regions);
            _brush.SetTexture("_Grain", Art.Grain);
            // doku kâğıt piksel ölçeğinde kalsın
            _brush.SetVector(IdGrainScale, new Vector4(Width / 96f, Height / 96f, 0, 0));
        }

        /// <summary>R8 + harmanlama (BlendOp Max) destekleniyorsa R8, yoksa eski ARGB32.</summary>
        static RenderTextureFormat StrokeFormat =>
            SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.R8) &&
            SystemInfo.SupportsBlendingOnRenderTextureFormat(RenderTextureFormat.R8)
                ? RenderTextureFormat.R8 : RenderTextureFormat.ARGB32;

        RenderTexture NewRT()
        {
            var rt = new RenderTexture(Width, Height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, useMipMap = false, name = "PaintLayer"
            };
            rt.Create();
            return rt;
        }

        public void Clear()
        {
            var prev = RenderTexture.active;
            RenderTexture.active = Texture;
            GL.Clear(false, true, new Color(0, 0, 0, 0));
            RenderTexture.active = prev;
        }

        public void ClearTo(RenderTexture rt)
        {
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            GL.Clear(false, true, new Color(0, 0, 0, 0));
            RenderTexture.active = prev;
        }

        // ---------------- Damgalar ----------------

        public void AddStamp(Vector2 uv, float radiusPx)
        {
            _stamps.Add(new Vector4(uv.x, uv.y, radiusPx / Width, radiusPx / Height));
        }

        /// <summary>Biriken damgaları çizgi katmanına tek seferde basar.</summary>
        public void Flush(int region, float opacity, float hardness, float grain)
        {
            if (_stamps.Count == 0) return;
            _brush.SetFloat(IdRegion, region);
            _brush.SetFloat(IdOpacity, opacity);
            _brush.SetFloat(IdHardness, hardness);
            _brush.SetFloat(IdGrainAmount, grain);

            var prev = RenderTexture.active;
            RenderTexture.active = Stroke;
            GL.PushMatrix();
            GL.LoadOrtho();
            _brush.SetPass(0);
            GL.Begin(GL.QUADS);
            foreach (var s in _stamps)
            {
                Quad(s.x, s.y, s.z, s.w);
            }
            GL.End();
            GL.PopMatrix();
            RenderTexture.active = prev;
            _stamps.Clear();
        }

        static readonly int IdStampTex = Shader.PropertyToID("_StampTex");

        /// <summary>Bir şekli (sprite dokusu) çizgi katmanına basar; ardından Commit ile boyanır.</summary>
        public void StampShape(Vector2 uv, float radiusPx, Texture shape, float angleDeg)
        {
            _brush.SetTexture(IdStampTex, shape);
            _brush.SetFloat(IdGrainAmount, 0.35f);
            var prev = RenderTexture.active;
            RenderTexture.active = Stroke;
            GL.PushMatrix();
            GL.LoadOrtho();
            _brush.SetPass(3);
            GL.Begin(GL.QUADS);
            float a = angleDeg * Mathf.Deg2Rad, cs = Mathf.Cos(a), sn = Mathf.Sin(a);
            void C(float lx, float ly)
            {
                float ox = (lx * cs - ly * sn) * radiusPx, oy = (lx * sn + ly * cs) * radiusPx;
                float px = uv.x + ox / Width, py = uv.y + oy / Height;
                GL.MultiTexCoord2(0, lx, ly);
                GL.MultiTexCoord2(1, px, py);
                GL.Vertex3(px, py, 0);
            }
            C(-1, -1); C(-1, 1); C(1, 1); C(1, -1);
            GL.End();
            GL.PopMatrix();
            RenderTexture.active = prev;
        }

        /// <summary>Çizgiyi boya katmanına işler (boya ya da silgi) ve çizgi katmanını temizler.</summary>
        public void Commit(Color color, bool erase)
        {
            _brush.SetColor(IdColor, color);
            Graphics.Blit(Stroke, Texture, _brush, erase ? 2 : 1);
            ClearTo(Stroke);
            Dirty = true;
        }

        public void CancelStroke()
        {
            _stamps.Clear();
            ClearTo(Stroke);
        }

        static void Quad(float x, float y, float rx, float ry)
        {
            Corner(-1, -1, x, y, rx, ry);
            Corner(-1, 1, x, y, rx, ry);
            Corner(1, 1, x, y, rx, ry);
            Corner(1, -1, x, y, rx, ry);
        }

        static void Corner(float lx, float ly, float x, float y, float rx, float ry)
        {
            float px = x + lx * rx, py = y + ly * ry;
            GL.MultiTexCoord2(0, lx, ly);
            GL.MultiTexCoord2(1, px, py);
            GL.Vertex3(px, py, 0);
        }

        // ---------------- Geri alma ----------------

        int _made;

        /// <summary>Havuzda hazır bekleyen boş geri alma dokusu sayısı: çizgi anında ayırma olmasın ama tümü peşinen ayrılmasın.</summary>
        const int SpareSnapshots = 2;

        /// <summary>
        /// Çizilmezken çağrılır: havuzda <see cref="SpareSnapshots"/> boş doku kalana kadar karede bir doku ekler.
        /// Önceden havuz açılışta hemen <paramref name="target"/> adede (~60 MB) dolduruluyordu; artık çocuk çizdikçe büyür.
        /// </summary>
        public void Prewarm(int target)
        {
            if (_pool.Count >= SpareSnapshots || _made >= Mathf.Min(target, _poolMax)) return;
            _pool.Push(NewRT());
            _made++;
        }

        /// <summary>Arka plandan dönünce GPU dokusu kaybolduysa yeniden oluşturur ve (varsa) son kaydı yükler.</summary>
        public bool EnsureCreated(Texture2D savedFallback = null, Rect? targetRect = null)
        {
            bool lost = false;
            if (Texture != null && !Texture.IsCreated())
            {
                Texture.Create();
                Clear();
                if (savedFallback != null)
                {
                    if (targetRect.HasValue) Load(savedFallback, targetRect.Value);
                    else Load(savedFallback);
                }
                lost = true;
            }
            if (Stroke != null && !Stroke.IsCreated())
            {
                Stroke.Create();
                ClearTo(Stroke);
                lost = true;
            }
            return lost;
        }

        public RenderTexture Snapshot()
        {
            if (_pool.Count == 0) _made++;
            var rt = _pool.Count > 0 ? _pool.Pop() : NewRT();
            if (!rt.IsCreated()) rt.Create();
            Graphics.CopyTexture(Texture, rt);
            return rt;
        }

        /// <summary>Artık gerekmeyen geri alma kopyasını havuza geri verir.</summary>
        public void Recycle(RenderTexture rt)
        {
            if (rt == null) return;
            if (_pool.Count < _poolMax && rt.width == Width && rt.height == Height) { _pool.Push(rt); return; }
            rt.Release();
            Object.Destroy(rt);
            _made--;
        }

        public void Restore(RenderTexture snap)
        {
            if (snap == null) return;
            Graphics.CopyTexture(snap, Texture);
            Dirty = true;
        }

        // ---------------- Kaydet / yükle ----------------

        /// <summary>Katmanın pikselleri (eşzamanlı; ekran kartını bekletir — yalnızca çıkışta/arka plana geçerken).</summary>
        public Color32[] ReadBackPixels()
        {
            var tex = ReadBack();
            var px = tex.GetPixels32();
            Object.Destroy(tex);
            return px;
        }

        public Texture2D ReadBack()
        {
            var prev = RenderTexture.active;
            RenderTexture.active = Texture;
            var tex = new Texture2D(Width, Height, TextureFormat.RGBA32, false, false);
            tex.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
            tex.Apply(false);
            RenderTexture.active = prev;
            return tex;
        }

        public void Load(Texture2D src)
        {
            if (src == null) return;
            // sRGB -> sRGB: okurken doğrusala, yazarken geri çevrilir; değerler korunur
            Graphics.Blit(src, Texture);
        }

        /// <summary>Kayıtlı boyayı katmanın bir bölümüne (0..1 dikdörtgen) yerleştirir; geri kalanı boş kalır.</summary>
        public void Load(Texture2D src, Rect target)
        {
            if (src == null) return;
            // CPU'da yerleştir: karıştırma (blend) olmadan, premultiplied değerler aynen korunur
            int x0 = Mathf.RoundToInt(target.x * Width), y0 = Mathf.RoundToInt(target.y * Height);
            int tw = Mathf.Clamp(Mathf.RoundToInt(target.width * Width), 1, Width - x0);
            int th = Mathf.Clamp(Mathf.RoundToInt(target.height * Height), 1, Height - y0);
            var sp = src.GetPixels32();
            var px = new Color32[Width * Height];
            for (int y = 0; y < th; y++)
            {
                int sy = Mathf.Min(src.height - 1, (int)((y + 0.5f) / th * src.height));
                for (int x = 0; x < tw; x++)
                {
                    int sx = Mathf.Min(src.width - 1, (int)((x + 0.5f) / tw * src.width));
                    px[(y + y0) * Width + x + x0] = sp[sy * src.width + sx];
                }
            }
            var tmp = new Texture2D(Width, Height, TextureFormat.RGBA32, false, false);
            tmp.SetPixels32(px);
            tmp.Apply(false);
            Graphics.Blit(tmp, Texture);
            Object.Destroy(tmp);
        }

        public void Release()
        {
            if (Texture != null) { Texture.Release(); Object.Destroy(Texture); }
            if (Stroke != null) { Stroke.Release(); Object.Destroy(Stroke); }
            while (_pool.Count > 0) { var rt = _pool.Pop(); if (rt != null) { rt.Release(); Object.Destroy(rt); } }
            if (_brush != null) Object.Destroy(_brush);
        }
    }
}
