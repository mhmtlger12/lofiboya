using System;
using UnityEngine;
using UnityEngine.UI;

namespace LofiBoya
{
    /// <summary>
    /// Nazik mola hatırlatıcısı (ebeveyn ayarı: kapalı / 10 / 20 / 30 / 45 dk).
    /// Süre dolunca tüm ekranı kaplayan sakin bir "Mola zamanı!" kartı çıkar, 5 dakika geri sayar.
    /// • Uygulamayı kapatıp açmak molayı atlatmaz (bitiş zamanı kayıtlı).
    /// • 10 dakikadan uzun ara verildiyse (çocuk zaten dinlendi) sayaç sıfırlanır.
    /// • Ebeveyn kilit sorusunu çözerek molayı bitirebilir.
    /// </summary>
    public class BreakTimer : MonoBehaviour
    {
        public static readonly int[] Options = { 0, 10, 20, 30, 45 };
        const float BreakSeconds = 5 * 60f;
        const long NaturalBreakSeconds = 10 * 60;

        public static bool Active { get; private set; }

        /// <summary>Editörde hızlı Play: mola açıkken durdurulduysa yeni oturum kısık müzik / kilitli geri tuşuyla başlamasın.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Active = false;

        float _played, _saveIn;
        bool _warned;
        GameObject _overlay;
        Text _countdown;
        RectTransform _barFill;

        static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        static long BreakUntil
        {
            get => long.TryParse(PlayerPrefs.GetString("breakUntil", "0"), out var v) ? v : 0;
            set { PlayerPrefs.SetString("breakUntil", value.ToString()); PlayerPrefs.Save(); }
        }

        long _shownLeft = long.MinValue;

        void Start()
        {
            _played = PlayerPrefs.GetFloat("playSec", 0);
            long last = long.TryParse(PlayerPrefs.GetString("playStamp", "0"), out var l) ? l : 0;
            if (Now - last >= NaturalBreakSeconds) _played = 0;
            if (SaveSystem.BreakMinutes > 0 && BreakUntil > Now) ShowOverlay();
        }

        void Update()
        {
            if (Active)
            {
                long left = BreakUntil - Now;
                // mola en çok BreakSeconds sürer: mola başlarken saat ileri ayarlıydı ve sonra düzeltildiyse
                // kalan süre saatlerce görünür, çocuk kilitli kalırdı
                if (left > (long)BreakSeconds)
                {
                    BreakUntil = Now + (long)BreakSeconds;
                    left = (long)BreakSeconds;
                }
                // metin yalnızca saniye değişince yenilenir (her karede yeni metin + yazı ağı kurulmasın)
                if (_countdown != null && left != _shownLeft)
                {
                    _shownLeft = left;
                    _countdown.text = Loc.T("break_wait", $"{Math.Max(0, left) / 60}:{Math.Max(0, left) % 60:00}");
                }
                if (_barFill != null)
                {
                    float progress = 1f - Mathf.Clamp01(left / BreakSeconds);
                    _barFill.anchorMax = new Vector2(Mathf.Max(0.06f, progress), 1f);
                }
                if (left <= 0) EndBreak(true);
                return;
            }
            int minutes = SaveSystem.BreakMinutes;
            if (minutes <= 0) return;
            // unscaledDeltaTime kırpılmaz: uygulama donup dönünce tek karede dakikalar sayılmasın (StatsClock gibi)
            float dt = Mathf.Min(Time.unscaledDeltaTime, 1f);
            _played += dt;
            _saveIn -= dt;
            if (_saveIn <= 0) Persist();
            // geçiş uyarısı: mola birden gelmesin, bir dakika önce haber verilir
            if (!_warned && minutes * 60f - _played <= 60f && minutes * 60f - _played > 5f)
            {
                _warned = true;
                Popup.Toast(Loc.T("break_soon"));
            }
            if (_played >= minutes * 60f)
            {
                _warned = false;
                BreakUntil = Now + (long)BreakSeconds;
                ShowOverlay();
            }
        }

        void Persist()
        {
            _saveIn = 10f;
            PlayerPrefs.SetFloat("playSec", _played);
            PlayerPrefs.SetString("playStamp", Now.ToString());
        }

        void OnApplicationPause(bool paused)
        {
            if (paused) { Persist(); PlayerPrefs.Save(); return; }
            // geri dönüş: uzun ara verdiyse yeni oturum
            long last = long.TryParse(PlayerPrefs.GetString("playStamp", "0"), out var l) ? l : 0;
            if (!Active && Now - last >= NaturalBreakSeconds) _played = 0;
        }

        void OnApplicationQuit() { Persist(); PlayerPrefs.Save(); }

        void ShowOverlay()
        {
            if (_overlay != null) return;
            Active = true;
            var root = App.I.SafeRoot;
            var ov = UIKit.Node("Break", root).Stretch(-UIKit.Bleed, -UIKit.Bleed, -UIKit.Bleed, -UIKit.Bleed);
            _overlay = ov.gameObject;
            var dim = ov.gameObject.AddComponent<Image>();
            dim.color = Theme.BgMid.WithAlpha(0f);
            Tween.To(dim, 0.6f, k => dim.color = Theme.BgMid.WithAlpha(0.97f * k));

            var fit = UIKit.Node("Fit", ov);
            fit.Place(new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(860, 1180));
            float sc = Mathf.Max(0.4f, Mathf.Min(1f, (root.rect.height - 60f) / 1180f, (root.rect.width - 40f) / 860f));
            fit.localScale = new Vector3(sc, sc, 1f);
            var holder = UIKit.Node("Holder", fit);
            holder.Place(new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(860, 1180));
            var card = UIKit.Card(holder, "Card", Theme.Card, 0.6f);
            ((RectTransform)card.transform.parent).Stretch();
            Tween.Pop(holder, 0.2f, 0.6f);

            var mascot = Mascot.Create(card.transform, 300, false);
            var mrt = (RectTransform)mascot.transform;
            mrt.anchorMin = mrt.anchorMax = new Vector2(0.5f, 1);
            mrt.anchoredPosition = new Vector2(0, -220);

            var t = UIKit.Label(card.transform, Loc.T("break_title"), 84, Theme.Text, TextAnchor.MiddleCenter, FontStyle.Bold);
            t.rectTransform.Band(true, 116, 405);
            t.resizeTextForBestFit = true;
            t.resizeTextMinSize = 48;
            t.resizeTextMaxSize = 84;
            var s = UIKit.Label(card.transform, Loc.T("break_sub"), 44, Theme.TextSoft);
            s.rectTransform.Band(true, 190, 525, 50);
            s.horizontalOverflow = HorizontalWrapMode.Wrap;
            s.resizeTextForBestFit = true;
            s.resizeTextMinSize = 28;
            s.resizeTextMaxSize = 44;

            // okuma bilmeyen çocuklar için görsel mola ilerleme çubuğu
            var track = UIKit.Box(card.transform, "BreakTrack", Theme.Lavender.WithAlpha(0.35f), null, 1.8f);
            track.rectTransform.Place(new Vector2(0.5f, 1f), new Vector2(0, -760), new Vector2(580, 38));
            var fill = UIKit.Box(track.transform, "Fill", Theme.Mint, null, 1.8f);
            _barFill = fill.rectTransform;
            _barFill.anchorMin = Vector2.zero;
            _barFill.anchorMax = new Vector2(0.06f, 1f);
            _barFill.offsetMin = _barFill.offsetMax = Vector2.zero;
            var star = UIKit.Box(_barFill, "Star", Theme.Butter, Art.Star5);
            star.type = Image.Type.Simple;
            star.preserveAspect = true;
            star.rectTransform.Place(new Vector2(1f, 0.5f), Vector2.zero, new Vector2(56, 56));

            _countdown = UIKit.Label(card.transform, "", 48, Theme.Text, TextAnchor.MiddleCenter, FontStyle.Bold);
            _shownLeft = long.MinValue;
            _countdown.rectTransform.Band(true, 74, 815);

            var cont = UIKit.Button(card.transform, Loc.T("break_continue"), Theme.Paper, Theme.TextSoft, 36, () =>
                ParentGate.Show(() => EndBreak(false)), 0.8f, false);
            var crt = (RectTransform)cont.transform;
            crt.anchorMin = crt.anchorMax = new Vector2(0.5f, 0);
            crt.sizeDelta = new Vector2(560, 110);
            crt.anchoredPosition = new Vector2(0, 100);

            Sfx.Star();
            Tween.Delay(1.6f, () => { if (mascot != null) mascot.Wave(2f); });
        }

        void EndBreak(bool naturally)
        {
            BreakUntil = 0;
            _played = 0;
            Persist();
            PlayerPrefs.Save();
            Active = false;
            if (_overlay == null) return;
            var ov = _overlay;
            _overlay = null;
            _countdown = null;
            _barFill = null;
            var cg = ov.AddComponent<CanvasGroup>();
            cg.blocksRaycasts = false;
            Tween.Fade(cg, 1f, 0f, 0.4f, () => { if (ov != null) Destroy(ov); });
        }

        /// <summary>Ayar değişince sayaç baştan başlar.</summary>
        public static void ResetCounter()
        {
            PlayerPrefs.SetFloat("playSec", 0);
            var bt = FindAnyObjectByType<BreakTimer>();
            if (bt != null) { bt._played = 0; bt._warned = false; }   // yeni sayaçta "bir dakika kaldı" uyarısı yine gelsin
        }
    }
}
