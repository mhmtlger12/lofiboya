using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace LofiBoya
{
    /// <summary>
    /// Tatlı kar yağışı. İki katman:
    /// • Arka plan: ekranların arkasında sürekli, yavaşça yağar; altta yumuşak bir kar örtüsü birikir.
    /// • Ön: ana ekran ve menülerde ekranın önünde de sürekli yağar; boyama/oyun ekranlarında söner.
    /// Hiçbir dokunuşu engellemez. Ayarlar'dan kapatılabilir; Sakin mod / sistem "animasyonları kaldır" açıkken yağmaz.
    /// </summary>
    public class Snowfall : MonoBehaviour
    {
        class Flake
        {
            public RectTransform rt;
            public Image img;
            public float speed, sway, swayFreq, phase, spin, alpha;
        }

        /// <summary>Kar şu an yağmalı mı (ayar açık ve hareket azaltma kapalı).</summary>
        public static bool Active => SaveSystem.SnowOn && !Motion.Reduced;

        const float GroundSeconds = 45f;   // alttaki kar örtüsünün tam birikme süresi

        /// <summary>
        /// Önde yağan kar yalnızca menü ekranlarında görünür. Boyama, kitap okuma, öğrenme oyunları ve
        /// çıkartma dünyasında çocuğun işine karışmasın diye yalnızca arkada yağar.
        /// </summary>
        static bool FrontAllowedHere()
        {
            var cur = App.I != null ? App.I.CurrentScreen : null;
            if (cur == null) return true;
            return cur.GetComponent<WelcomeScreen>() != null || cur.GetComponent<GalleryScreen>() != null
                || cur.GetComponent<LibraryScreen>() != null || cur.GetComponent<AlbumScreen>() != null
                || cur.GetComponent<StickerScreen>() != null;
        }

        /// <summary>Şu anki ekran arka planı tamamen örtüyor mu (Öğren menüsü)? Örtülüyken arkadaki kar boşuna çalışmaz.</summary>
        static bool BackHiddenHere()
        {
            var cur = App.I != null ? App.I.CurrentScreen : null;
            return cur != null && cur.TryGetComponent<LearnScreen>(out var learn) && learn.CoversBackground;
        }

        readonly List<Flake> _flakes = new();
        readonly List<(RectTransform rt, float from, float to)> _ground = new();
        RectTransform _rt;
        CanvasGroup _cg;
        bool _front;
        float _age;

        public static Snowfall Create(Transform parent, bool front)
        {
            var rt = UIKit.Node(front ? "SnowFront" : "Snow", parent).Stretch();
            var s = rt.gameObject.AddComponent<Snowfall>();
            s._front = front;
            UIKit.SubCanvas(rt, false);   // tanelerin hareketi tüm ekranı yeniden kurdurmasın
            return s;
        }

        void Start()
        {
            _rt = (RectTransform)transform;
            _cg = gameObject.AddComponent<CanvasGroup>();
            _cg.blocksRaycasts = false;
            _cg.interactable = false;
            _cg.alpha = _front ? 0f : (Active ? 1f : 0f);

            if (!_front) BuildGround();
            int n = _front ? 30 : 44;
            float h = Height;
            for (int i = 0; i < n; i++)
            {
                var f = MakeFlake();
                // açılışta taneler ekrana dağılmış başlar: kar hemen görünür, beklemeden yağar
                float y = -Random.Range(-60f, h);
                f.rt.anchoredPosition = new Vector2(0, y);
                _flakes.Add(f);
            }
        }

        float Height => Mathf.Max(_rt.rect.height, 800f);

        Flake MakeFlake()
        {
            // derinlik: uzaktakiler küçük, soluk, yavaş; yakındakiler büyük, net, biraz daha hızlı
            float depth = Random.value;
            bool crystal = depth > 0.45f && Random.value < (_front ? 0.6f : 0.45f);
            float size = Mathf.Lerp(_front ? 16f : 12f, _front ? 44f : 36f, depth);
            if (crystal) size *= 1.55f;

            var sprite = crystal ? Art.Snowflake : depth < 0.4f ? UIKit.Blob : Art.Dot;
            var tint = crystal ? new Color(0.94f, 0.97f, 1f) : Color.white;
            var img = UIKit.Box(transform, "Flake", tint, sprite);
            img.type = Image.Type.Simple;
            img.raycastTarget = false;
            if (depth > 0.4f)
            {
                // açık pastel arka planda da seçilsin diye çok hafif mor gölge
                var sh = img.gameObject.AddComponent<Shadow>();
                sh.effectColor = Theme.Text.WithAlpha(0.13f);
                sh.effectDistance = new Vector2(0, -2);
            }
            var rt = img.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(Random.Range(0.02f, 0.98f), 1f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(size, size);
            rt.localEulerAngles = new Vector3(0, 0, Random.Range(0f, 60f));

            return new Flake
            {
                rt = rt, img = img,
                speed = Mathf.Lerp(38f, 105f, depth) * Random.Range(0.85f, 1.15f),
                sway = Mathf.Lerp(14f, 46f, depth),
                swayFreq = Random.Range(0.35f, 0.8f),
                phase = Random.Range(0f, 10f),
                spin = crystal ? Random.Range(-28f, 28f) : 0f,
                alpha = Mathf.Lerp(0.5f, 0.97f, depth),
            };
        }

        /// <summary>Altta yuvarlak tepeler gibi duran, zamanla yavaşça yükselen kar örtüsü.</summary>
        void BuildGround()
        {
            var xs = new[] { 0.08f, 0.38f, 0.66f, 0.94f };
            var ws = new[] { 760f, 640f, 720f, 680f };
            for (int i = 0; i < xs.Length; i++)
            {
                var img = UIKit.Box(transform, "Drift", Color.white.WithAlpha(0.92f), UIKit.Blob);
                img.type = Image.Type.Simple;
                img.raycastTarget = false;
                var rt = img.rectTransform;
                rt.anchorMin = rt.anchorMax = new Vector2(xs[i], 0f);
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = new Vector2(ws[i], ws[i] * 0.42f);
                float hidden = -ws[i] * 0.21f - 10f, shown = -ws[i] * 0.06f + (i % 2) * 14f;
                rt.anchoredPosition = new Vector2(0, hidden);
                _ground.Add((rt, hidden, shown));
            }
        }

        void Update()
        {
            if (_rt == null) return;
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            bool on = Active;
            _age += dt;

            if (_front)
            {
                // menü ekranlarında yumuşakça belirir; boyama/oyun ekranına geçince ya da ayar kapanınca usulca söner
                bool showing = on && FrontAllowedHere();
                _cg.alpha = Mathf.MoveTowards(_cg.alpha, showing ? 1f : 0f, dt / (showing ? 0.8f : 0.4f));
                if (!showing && _cg.alpha <= 0f) return;   // görünmezken hiç çalışmaz
            }
            else
            {
                _cg.alpha = Mathf.MoveTowards(_cg.alpha, on ? 1f : 0f, dt / 0.8f);
                if (!on && _cg.alpha <= 0f) return;   // kapalıyken hiç çalışmaz
                if (BackHiddenHere()) return;          // ekran tamamen örtülü: taneler yerinde bekler, menüden çıkınca sürer
                float g = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(_age / GroundSeconds));
                foreach (var (rt, from, to) in _ground) rt.anchoredPosition = new Vector2(0, Mathf.Lerp(from, to, g));
            }

            float t = Time.unscaledTime, h = Height;
            foreach (var f in _flakes)
            {
                var p = f.rt.anchoredPosition;
                p.y -= f.speed * dt;
                p.x = Mathf.Sin(t * f.swayFreq + f.phase) * f.sway;
                float size = f.rt.sizeDelta.y;
                if (p.y < -h - size)
                {
                    // ekranın altından çıkan tane yeniden tepeden düşer: kar hiç bitmez
                    p.y = size + Random.Range(0f, 80f);
                    var a = f.rt.anchorMin;
                    a.x = Random.Range(0.02f, 0.98f);
                    f.rt.anchorMin = f.rt.anchorMax = a;
                }
                f.rt.anchoredPosition = p;
                if (f.spin != 0f) f.rt.localEulerAngles = new Vector3(0, 0, f.rt.localEulerAngles.z + f.spin * dt);
                // hafif ışıldama
                f.img.color = f.img.color.WithAlpha(f.alpha * (0.85f + 0.15f * Mathf.Sin(t * 1.3f + f.phase)));
            }
        }
    }
}
