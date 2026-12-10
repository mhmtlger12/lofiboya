using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Android;
using UnityEditor.Build;
using UnityEngine;

namespace LofiBoya.EditorTools
{
    /// <summary>
    /// Play Store ayarları ve imza.
    /// İmza anahtarı repo DIŞINDA tutulur: games_v2/keys/upload-keystore.jks + key.properties (.gitignore'da).
    /// Şifreler hiçbir dosyaya yazılmaz; editör her açıldığında key.properties'ten belleğe alınır.
    /// </summary>
    [InitializeOnLoad]
    public static class AndroidSetup
    {
        public const string PackageName = "com.snapload.app";   // eski uygulamanın paket adı (aynı mağaza kaydı)
        public const int VersionCode = 42;                       // ilk yeni sürüm; eski uygulama 41'de kalmıştı
        // Her AAB build'i sürüm kodunu otomatik bir artırır (AndroidBuildFixes): 43 -> 2.0.1, 44 -> 2.0.2 ...
        public static string VersionNameFor(int code) => "2.0." + Mathf.Max(0, code - VersionCode);

        /// <summary>Sürüm kodunu bir artırır (en az VersionCode) ve sürüm adını ona göre ayarlar.</summary>
        public static int BumpVersion()
        {
            int code = Mathf.Max(PlayerSettings.Android.bundleVersionCode + 1, VersionCode);
            PlayerSettings.Android.bundleVersionCode = code;
            PlayerSettings.bundleVersion = VersionNameFor(code);
            AssetDatabase.SaveAssets();
            Debug.Log($"[LofiBoya] Sürüm: {PlayerSettings.bundleVersion} ({code})");
            return code;
        }

        static string KeysDir => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "keys"));

        static AndroidSetup()
        {
            EditorApplication.delayCall += () => ApplySigning(false);
        }

        [MenuItem("Lofi Boya/Android Ayarlarını Uygula")]
        public static void ApplyAll()
        {
            var t = NamedBuildTarget.Android;
            PlayerSettings.companyName = "LofiBoya";
            PlayerSettings.productName = "Lofi Boya";
            PlayerSettings.SetApplicationIdentifier(t, PackageName);
            int code = Mathf.Max(PlayerSettings.Android.bundleVersionCode, VersionCode);
            PlayerSettings.Android.bundleVersionCode = code;
            PlayerSettings.bundleVersion = VersionNameFor(code);
            PlayerSettings.SetScriptingBackend(t, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64 | AndroidArchitecture.ARMv7;
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel26;
            // Auto değil: başka makinede/SDK'da farklı targetSdk çıkmasın (Google Play: 31 Ağustos 2026'dan beri API 36)
            PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevel36;
            PlayerSettings.Android.preferredInstallLocation = AndroidPreferredInstallLocation.Auto;   // preferExternal eskidi
            // Android Frame Pacing (Swappy): kareler ekran yenilemesine düzgün hizalanır, titreme ve boşa harcanan pil azalır
            PlayerSettings.Android.optimizedFramePacing = true;
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;
            PlayerSettings.Android.renderOutsideSafeArea = true;
            PlayerSettings.runInBackground = false;
            EditorUserBuildSettings.buildAppBundle = true;
            ApplyIcons();
            ApplyPrivacy();
            ApplySigning(true);
            AssetDatabase.SaveAssets();
            Debug.Log($"[LofiBoya] Android: {PackageName} v{PlayerSettings.bundleVersion} ({code}), IL2CPP ARM64+ARMv7, AAB");
        }

        /// <summary>
        /// Çocuk uygulaması (Google Play Aileler politikası): oyuncu tarafında Unity'ye donanım istatistiği ve
        /// motor tanılama verisi gönderilmez. Ayar adları ProjectSettings YAML anahtarlarıdır; bulunamazsa uyarı verilir.
        /// </summary>
        [MenuItem("Lofi Boya/Gizlilik Ayarlarını Uygula (veri toplama kapalı)")]
        public static void ApplyPrivacy()
        {
            SetBool("ProjectSettings/ProjectSettings.asset", "submitAnalytics", false);
            SetBool("ProjectSettings/UnityConnectSettings.asset", "InsightsSettings.m_EngineDiagnosticsEnabled", false);
        }

        static void SetBool(string assetPath, string property, bool value)
        {
            var assets = AssetDatabase.LoadAllAssetsAtPath(assetPath);
            if (assets == null || assets.Length == 0) { Debug.LogWarning($"[LofiBoya] Ayar dosyası yok: {assetPath}"); return; }
            var so = new SerializedObject(assets[0]);
            var p = so.FindProperty(property);
            if (p == null) { Debug.LogWarning($"[LofiBoya] Ayar bulunamadı: {assetPath} / {property}"); return; }
            if (p.boolValue == value) return;
            p.boolValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
            Debug.Log($"[LofiBoya] {property} = {value}");
        }

        /// <summary>Uygulama ikonu: Assets/Art/AppIcon (magaza_gorselleri.py üretir).</summary>
        public static void ApplyIcons()
        {
            const string dir = "Assets/Art/AppIcon/";
            var legacy = AssetDatabase.LoadAssetAtPath<Texture2D>(dir + "ikon.png");
            var bg = AssetDatabase.LoadAssetAtPath<Texture2D>(dir + "ikon_arka.png");
            var fg = AssetDatabase.LoadAssetAtPath<Texture2D>(dir + "ikon_on.png");
            if (legacy == null) { Debug.LogWarning("[LofiBoya] İkon bulunamadı: " + dir); return; }
            PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { legacy }, IconKind.Any);
            var t = NamedBuildTarget.Android;
            foreach (var kind in PlayerSettings.GetSupportedIconKinds(t))
            {
                var icons = PlayerSettings.GetPlatformIcons(t, kind);
                foreach (var icon in icons)
                {
                    if (kind == AndroidPlatformIconKind.Adaptive && bg != null && fg != null) icon.SetTextures(bg, fg);
                    else icon.SetTexture(legacy);
                }
                PlayerSettings.SetPlatformIcons(t, kind, icons);
            }
            Debug.Log("[LofiBoya] Uygulama ikonu ayarlandı");
        }

        /// <summary>keys/key.properties varsa imzayı ayarla.</summary>
        public static bool ApplySigning(bool log)
        {
            var props = Path.Combine(KeysDir, "key.properties");
            var jks = Path.Combine(KeysDir, "upload-keystore.jks");
            if (!File.Exists(props) || !File.Exists(jks))
            {
                if (log) Debug.LogWarning("[LofiBoya] İmza anahtarı bulunamadı: " + KeysDir);
                return false;
            }
            var map = new Dictionary<string, string>();
            foreach (var line in File.ReadAllLines(props))
            {
                int i = line.IndexOf('=');
                if (i > 0) map[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
            }
            PlayerSettings.Android.useCustomKeystore = true;
            PlayerSettings.Android.keystoreName = jks;
            PlayerSettings.Android.keystorePass = map.GetValueOrDefault("storePassword", "");
            PlayerSettings.Android.keyaliasName = map.GetValueOrDefault("keyAlias", "upload");
            PlayerSettings.Android.keyaliasPass = map.GetValueOrDefault("keyPassword", "");
            if (log) Debug.Log("[LofiBoya] İmza: " + jks + " / alias " + PlayerSettings.Android.keyaliasName);
            return true;
        }

        [MenuItem("Lofi Boya/Play Store için AAB Oluştur")]
        public static void BuildAab()
        {
            ApplyAll();
            if (!ApplySigning(true)) { Debug.LogError("[LofiBoya] İmza yok, AAB oluşturulmadı."); return; }
            var dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Builds"));
            Directory.CreateDirectory(dir);
            int oldCode = PlayerSettings.Android.bundleVersionCode;
            string oldName = PlayerSettings.bundleVersion;
            int code = BumpVersion();
            AndroidBuildFixes.SkipBumpOnce = true;
            var path = Path.Combine(dir, $"LofiBoya-{VersionNameFor(code)}-{code}.aab");
            var scenes = new List<string>();
            foreach (var s in EditorBuildSettings.scenes) if (s.enabled) scenes.Add(s.path);
            UnityEditor.Build.Reporting.BuildReport report = null;
            try
            {
                report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = scenes.ToArray(),
                    locationPathName = path,
                    target = BuildTarget.Android,
                    options = BuildOptions.None,
                });
            }
            finally
            {
                AndroidBuildFixes.SkipBumpOnce = false;   // build erken düşerse sonraki build'in sürümü atlanmasın
                // başarısız build sürüm kodunu harcamasın: ayarlar ile Play'e giden AAB arasında kayma olmasın
                if (report == null || report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
                {
                    PlayerSettings.Android.bundleVersionCode = oldCode;
                    PlayerSettings.bundleVersion = oldName;
                    AssetDatabase.SaveAssets();
                    Debug.LogWarning($"[LofiBoya] Build başarısız: sürüm {oldName} ({oldCode}) olarak geri alındı.");
                }
            }
            if (report == null) return;
            Debug.Log($"[LofiBoya] Build: {report.summary.result} -> {path} ({report.summary.totalSize / (1024 * 1024)} MB)");
        }
    }
}
