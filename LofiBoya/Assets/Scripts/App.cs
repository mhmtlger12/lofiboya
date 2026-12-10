using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
#endif

namespace LofiBoya
{
    public interface IScreen
    {
        /// <summary>Android geri tuşu / Esc. true dönerse işlendi.</summary>
        bool OnBack();
    }

    /// <summary>
    /// Oyunun giriş noktası. Sahneye bir şey eklemeye gerek yok: oyun açılınca kendini kurar.
    /// Arka plan + süzülen baloncuklar kalıcıdır, ekranlar üstünde yumuşak geçişlerle değişir.
    /// </summary>
    public class App : MonoBehaviour
    {
        public static App I { get; private set; }
        public Canvas Canvas { get; private set; }
        public RectTransform SafeRoot { get; private set; }

        RectTransform _screens;
        CanvasScaler _scaler;
        Vector2Int _lastScreen;
        Rect _lastSafe;

        /// <summary>
        /// Tasarım 1080x1920 (9:16). Ölçek, ham ekrana göre değil içeriğin gerçekten durduğu güvenli alan sütununa
        /// (SafeRoot) göre seçilir: sütun her zaman en az 1080 geniş ve 1920 yüksek olur, öğeler üst üste binmez.
        /// (Eskiden ham ekran oranına bakılıyordu; çentikli ya da sistem çubuklu 16:9 telefonda güvenli alan
        /// 1920'nin altına düşüyor, Öğren oyunlarında soru bandı oyun alanına biniyordu.)
        /// Ekran ya da güvenli alan değişince (döndürme, katlanabilir telefon, simülatörde cihaz değişimi) yeniden hesaplanır.
        /// </summary>
        void ApplyScale()
        {
            if (_scaler == null || Screen.width <= 0 || Screen.height <= 0) return;
            _lastScreen = new Vector2Int(Screen.width, Screen.height);
            _lastSafe = Screen.safeArea;
            var sa = _lastSafe;
            if (sa.width <= 0 || sa.height <= 0) sa = new Rect(0, 0, Screen.width, Screen.height);
            float colW = Mathf.Min(sa.width, sa.height * SafeArea.MaxAspect);   // SafeArea'nın kurduğu sütunla aynı
            _scaler.scaleFactor = Mathf.Max(0.01f, Mathf.Min(colW / 1080f, sa.height / 1920f));
        }

        /// <summary>İçerik alanının (güvenli alan sütunu) genişliği: tablette 1080'den büyük olur.</summary>
        public float CanvasWidth => SafeRoot != null && SafeRoot.rect.width > 0 ? SafeRoot.rect.width
            : Canvas != null ? ((RectTransform)Canvas.transform).rect.width : 1080f;
        /// <summary>
        /// Güvenli alanın üstünde kalan pay (saat/kamera çubuğu), arayüz biriminde. Üst süs resimleri bu kadar
        /// yukarı taşınırsa ekranın en üstüne kadar uzanır; düğmeler güvenli alanda kalır.
        /// </summary>
        public float SafeTopInset
        {
            get
            {
                if (SafeRoot == null || !(SafeRoot.parent is RectTransform parent)) return 0f;
                return Mathf.Max(0f, parent.rect.height * (1f - SafeRoot.anchorMax.y));
            }
        }
        GameObject _current;
        /// <summary>Şu an açık ekran (kar yağışı gibi süslerin hangi ekranda görüneceğine karar vermek için).</summary>
        public GameObject CurrentScreen => _current;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (FindAnyObjectByType<App>() == null) new GameObject("LofiBoya").AddComponent<App>();
        }

        void Awake()
        {
            if (I != null) { Destroy(gameObject); return; }
            I = this;
            DontDestroyOnLoad(gameObject);
            Application.targetFrameRate = 60;
            // oyunda fizik nesnesi yok (arayüz dokunuşları fizik kullanmaz): 3B/2B fizik saniyede 50 kez boşuna çalışmasın
            Physics.simulationMode = SimulationMode.Script;
            Physics2D.simulationMode = SimulationMode2D.Script;
            Screen.sleepTimeout = SleepTimeout.SystemSetting;
            AllowTabletRotation();
            Input2D();
            Loc.Init();
            Sfx.Init();
            Loc.Changed += ShowWelcome;
            BuildCanvas();
            ShowWelcome();
            gameObject.AddComponent<BreakTimer>();
            gameObject.AddComponent<StatsClock>();
            gameObject.AddComponent<A11y>();   // TalkBack / Anahtarla Erişim
        }

        // Statik olaylara verilen abonelikler bu nesneyle birlikte kalkmalı: yoksa (editörde hızlı Play ya da
        // ileride sahne yenilenirse) dil değişince yok edilmiş App çağrılır.
        void OnDestroy()
        {
            if (I != this) return;
            Loc.Changed -= ShowWelcome;
            Application.quitting -= SaveSystem.WaitAll;
            I = null;
        }

        /// <summary>
        /// Telefon dikey kalır. Tablet (kısa kenarı ~3.4 inçten büyük) dört yöne de döner: sınıfta tabletler
        /// çoğunlukla yatay tutulur. Yatayda içerik ortada dikey bir sütundur (bkz. SafeArea).
        /// </summary>
        static void AllowTabletRotation()
        {
#if !UNITY_EDITOR
            float dpi = Screen.dpi;
            int shortPx = Mathf.Min(Screen.width, Screen.height);
            // bazı ucuz Android tabletler dpi=0 döner; kısa kenarı >= 1200 px ise tablet sayılır
            bool isTablet = dpi > 0 ? (shortPx / dpi) >= 3.4f : shortPx >= 1200;
            if (!isTablet) return;
            Screen.autorotateToPortrait = true;
            Screen.autorotateToPortraitUpsideDown = true;
            Screen.autorotateToLandscapeLeft = true;
            Screen.autorotateToLandscapeRight = true;
            Screen.orientation = ScreenOrientation.AutoRotation;
#endif
        }

        void Input2D()
        {
            if (FindAnyObjectByType<EventSystem>() != null) return;
            var es = new GameObject("EventSystem", typeof(EventSystem));
            DontDestroyOnLoad(es);
#if ENABLE_INPUT_SYSTEM
            var module = es.AddComponent<InputSystemUIInputModule>();
            if (module.actionsAsset == null) module.AssignDefaultActions();
#else
            es.AddComponent<StandaloneInputModule>();
#endif
        }

        void BuildCanvas()
        {
            var cam = Camera.main;
            if (cam != null)
            {
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Theme.BgMid;
            }

            var go = new GameObject("Canvas", typeof(RectTransform));
            go.layer = 5;
            go.transform.SetParent(transform, false);
            Canvas = go.AddComponent<Canvas>();
            Canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            Canvas.pixelPerfect = false;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;   // ölçek ApplyScale'de güvenli alandan hesaplanır
            _scaler = scaler;
            ApplyScale();
            scaler.referencePixelsPerUnit = 100;
            go.AddComponent<GraphicRaycaster>();

            // Kalıcı arka plan
            var bg = UIKit.Node("Background", go.transform).Stretch();
            var raw = bg.gameObject.AddComponent<RawImage>();
            raw.texture = UIKit.Gradient(Theme.BgTop, Theme.BgMid, Theme.BgBottom);
            raw.raycastTarget = false;
            var decor = UIKit.Node("Decor", go.transform).Stretch();
            decor.gameObject.AddComponent<BackgroundDecor>();
            Application.quitting += SaveSystem.WaitAll;   // kapanırken arka planda yazılan kayıtlar yarım kalmasın
            UIKit.SubCanvas(decor, false);   // süzülen baloncuklar her kare tüm ekranı yeniden kurdurmasın
            Snowfall.Create(go.transform, false);   // ekranların arkasında kar (ayar kapalıyken görünmez)

            SafeRoot = UIKit.Node("Safe", go.transform).Stretch();
            SafeRoot.gameObject.AddComponent<SafeArea>();
            _screens = UIKit.Node("Screens", SafeRoot).Stretch();
            // ana ekran ve menülerde kar ekranın önünde de yağar (dokunuşu engellemez); açılan pencereler üstünde kalır
            Snowfall.Create(SafeRoot, true);
        }

        void Update()
        {
            if (Screen.width != _lastScreen.x || Screen.height != _lastScreen.y || Screen.safeArea != _lastSafe) ApplyScale();
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame) Back();
#else
            if (Input.GetKeyDown(KeyCode.Escape)) Back();
#endif
        }

        void Back()
        {
            if (Popup.BackModal()) return; // önce açık pencere kapanır (molada açılan ebeveyn penceresi dahil)
            if (BreakTimer.Active) return; // mola sırasında geri tuşu molayı atlatmaz, ekran değişmez
            if (_current != null && _current.TryGetComponent<IScreen>(out var s) && s.OnBack()) return;
        }

        /// <summary>Yeni ekranı kurar; eskisi solarak kaybolur, yenisi hafifçe yukarı kayarak gelir.</summary>
        public T Show<T>(Action<T> setup = null) where T : MonoBehaviour
        {
            if (_current != null)
            {
                var old = _current;
                var og = old.GetComponent<CanvasGroup>();
                og.interactable = false;
                og.blocksRaycasts = false;
                Tween.Fade(og, og.alpha, 0f, 0.22f, () => Destroy(old));
            }

            var rt = UIKit.Node(typeof(T).Name, _screens).Stretch();
            var cg = rt.gameObject.AddComponent<CanvasGroup>();
            var screen = rt.gameObject.AddComponent<T>();
            setup?.Invoke(screen);
            _current = rt.gameObject;
            cg.alpha = 0;
            float slide = Motion.Reduced ? 0f : -40f;   // hareket azaltma: kaymadan, yalnızca solarak gelir
            rt.anchoredPosition = new Vector2(0, slide);
            Tween.To(rt, 0.4f, k =>
            {
                cg.alpha = k;
                rt.anchoredPosition = new Vector2(0, slide * (1 - k));
            }, Tween.OutCubic, 0.08f);
            return screen;
        }

        public void ShowWelcome() => Show<WelcomeScreen>();
        public void ShowGallery(string group = null) => Show<GalleryScreen>(s => s.Group = group);
        public void ShowColoring(string group, string id) => Show<ColoringScreen>(s => { s.Group = group; s.Id = id; });
        public void ShowStickers() => Show<StickerScreen>();
        public void ShowLearn() => Show<LearnScreen>();
        public void ShowAlbum() => Show<AlbumScreen>();
        public void ShowLibrary() => Show<LibraryScreen>();
        public void ShowBook(string id) => Show<BookScreen>(s => s.BookId = id);
        /// <summary>Çıkartma Dünyası; <paramref name="back"/> geri tuşunun döneceği ekran (yoksa ana menü).</summary>
        public void ShowStickerWorld(Action back = null) => Show<StickerWorldScreen>(s => s.BackTo = back);
    }
}
