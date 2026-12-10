using System;
using System.IO;
#if UNITY_IOS && !UNITY_EDITOR
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
#endif
using UnityEngine;

namespace LofiBoya
{
    /// <summary>
    /// Bitmiş resmi telefonun galerisine kaydeder: Android 10+ MediaStore (izin gerekmez),
    /// "Pictures/Lofi Boya" albümüne; iOS'ta Fotoğraflar'a (yalnızca ekleme izni).
    /// Galeriye kaydedilemezse (eski Android, izin reddi, yazma hatası, editör) uygulamanın kendi klasörüne yazar.
    /// </summary>
    public static class PhotoSaver
    {
        /// <summary>Galeriye kaydedilemeyince resimlerin düştüğü uygulama içi klasör (veri sıfırlamada silinir).</summary>
        public const string LocalFolder = "Resimlerim";

        /// <summary>Kaydın sonucu: Ok yalnızca resim gerçekten bir yere (galeri ya da uygulama klasörü) yazıldıysa true.</summary>
        public readonly struct Result
        {
            public readonly bool Ok;
            public readonly string Message;
            public Result(bool ok, string message) { Ok = ok; Message = message; }
        }

        /// <summary>
        /// Resmi kaydeder; sonuç <paramref name="done"/> ile bildirilir. Android ve editörde hemen (aynı çağrı içinde),
        /// iOS'ta izin penceresi ve Fotoğraflar yazımı bitince ana iş parçacığında. Doku çağrıdan hemen sonra yok edilebilir.
        /// </summary>
        public static void Save(Texture2D image, string title, Action<Result> done)
        {
            byte[] png = image.EncodeToPNG();
            string file = "LofiBoya_" + Speech.Slug(title) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", System.Globalization.CultureInfo.InvariantCulture) + ".png";
#if UNITY_ANDROID && !UNITY_EDITOR
            if (SaveToMediaStore(png, file)) { done?.Invoke(new Result(true, Loc.T("saved_gallery"))); return; }
#elif UNITY_IOS && !UNITY_EDITOR
            if (SaveToPhotos(png, file, done)) return;   // sonuç sonra gelir (izin + yazım asenkron)
#endif
            done?.Invoke(SaveLocal(png, file));
        }

        /// <summary>Uygulamanın kendi klasörüne yazar (galeri yoksa / izin verilmediyse).</summary>
        static Result SaveLocal(byte[] png, string file)
        {
            try
            {
                var dir = Path.Combine(Application.persistentDataPath, LocalFolder);
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir, file), png);
#if UNITY_EDITOR
                Debug.Log("Resim kaydedildi: " + Path.Combine(dir, file));
#endif
                return new Result(true, Loc.T("saved_local"));
            }
            catch (Exception e)
            {
                Debug.LogWarning(e.Message);
                return new Result(false, Loc.T("save_failed"));
            }
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        /// <summary>
        /// Android 10+ MediaStore. Kayıt "yazılıyor" (is_pending=1) olarak açılır, galeri yarım dosyayı göstermez;
        /// yazım bitince yayımlanır. Herhangi bir hatada açılan kayıt silinir (galeride 0 baytlık bozuk resim kalmaz).
        /// </summary>
        static bool SaveToMediaStore(byte[] png, string file)
        {
            AndroidJavaObject resolver = null, uri = null;
            try
            {
                using var ver = new AndroidJavaClass("android.os.Build$VERSION");
                if (ver.GetStatic<int>("SDK_INT") < 29) return false;

                using var up = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var act = up.GetStatic<AndroidJavaObject>("currentActivity");
                resolver = act.Call<AndroidJavaObject>("getContentResolver");
                using var one = new AndroidJavaObject("java.lang.Integer", 1);
                using var values = new AndroidJavaObject("android.content.ContentValues");
                values.Call("put", "_display_name", file);
                values.Call("put", "mime_type", "image/png");
                values.Call("put", "relative_path", "Pictures/Lofi Boya");
                values.Call("put", "is_pending", one);
                using var media = new AndroidJavaClass("android.provider.MediaStore$Images$Media");
                using var uriBase = media.GetStatic<AndroidJavaObject>("EXTERNAL_CONTENT_URI");
                uri = resolver.Call<AndroidJavaObject>("insert", uriBase, values);
                // depolama doluysa / izin yoksa insert null döner: yerel kayda düş
                if (uri == null) throw new Exception("MediaStore insert null");

                using (var stream = resolver.Call<AndroidJavaObject>("openOutputStream", uri))
                {
                    if (stream == null) throw new Exception("openOutputStream null");
                    try { stream.Call("write", png); stream.Call("flush"); }
                    finally { stream.Call("close"); }
                }

                using var zero = new AndroidJavaObject("java.lang.Integer", 0);
                using var publish = new AndroidJavaObject("android.content.ContentValues");
                publish.Call("put", "is_pending", zero);
                // update(Uri, ContentValues, String, String[]): null argümanlar için imza açıkça verilir
                if (ResolverInt(resolver, "update", "(Landroid/net/Uri;Landroid/content/ContentValues;Ljava/lang/String;[Ljava/lang/String;)I",
                        uri.GetRawObject(), publish.GetRawObject(), IntPtr.Zero, IntPtr.Zero) < 1)
                    throw new Exception("MediaStore publish failed");

                uri.Dispose();
                resolver.Dispose();
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("Galeriye kaydedilemedi: " + e.Message);
                if (uri != null && resolver != null)
                {
                    try
                    {
                        ResolverInt(resolver, "delete", "(Landroid/net/Uri;Ljava/lang/String;[Ljava/lang/String;)I",
                            uri.GetRawObject(), IntPtr.Zero, IntPtr.Zero);
                    }
                    catch (Exception e2) { Debug.LogWarning("Yarım galeri kaydı silinemedi: " + e2.Message); }
                }
                uri?.Dispose();
                resolver?.Dispose();
                return false;
            }
        }

        /// <summary>ContentResolver'ın int dönen bir metodunu açık JNI imzasıyla çağırır (null argümanlar için).</summary>
        static int ResolverInt(AndroidJavaObject resolver, string method, string signature, params IntPtr[] args)
        {
            var mid = AndroidJNI.GetMethodID(resolver.GetRawClass(), method, signature);
            if (mid == IntPtr.Zero)
            {
                AndroidJNI.ExceptionClear();
                throw new Exception("ContentResolver." + method + " bulunamadı");
            }
            var jargs = new jvalue[args.Length];
            for (int i = 0; i < args.Length; i++) jargs[i].l = args[i];
            int r = AndroidJNI.CallIntMethod(resolver.GetRawObject(), mid, jargs);
            if (AndroidJNI.ExceptionOccurred() != IntPtr.Zero)
            {
                AndroidJNI.ExceptionClear();
                throw new Exception("ContentResolver." + method + " hata verdi");
            }
            return r;
        }
#endif

#if UNITY_IOS && !UNITY_EDITOR
        // Native sonuç kodları: 1 = Fotoğraflar'a kaydedildi, 0 = izin yok/reddedildi, -1 = yazılamadı.
        delegate void PhotoCallback(int requestId, int result);

        [DllImport("__Internal")] static extern void LofiBoya_SaveImageToPhotosAsync(string path, int requestId, PhotoCallback cb);

        class Pending { public byte[] png; public string file; public Action<Result> done; public SynchronizationContext ctx; }
        static readonly Dictionary<int, Pending> _pending = new();
        static int _nextId;

        /// <summary>Geçici PNG'yi yazar ve native kaydı başlatır. false: başlatılamadı (hemen yerel kayda düşülür).</summary>
        static bool SaveToPhotos(byte[] png, string file, Action<Result> done)
        {
            try
            {
                var tmp = Path.Combine(Application.temporaryCachePath, file);
                File.WriteAllBytes(tmp, png);   // native taraf iş bitince (başarılı ya da değil) bu dosyayı siler
                int id;
                lock (_pending)
                {
                    id = ++_nextId;
                    _pending[id] = new Pending { png = png, file = file, done = done, ctx = SynchronizationContext.Current };
                }
                LofiBoya_SaveImageToPhotosAsync(tmp, id, OnNativeResult);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("iOS Galeriye kaydedilemedi: " + e.Message);
                return false;
            }
        }

        /// <summary>Native taraftan (herhangi bir iş parçacığında) gelir; sonucu Unity ana iş parçacığına taşır.</summary>
        [AOT.MonoPInvokeCallback(typeof(PhotoCallback))]
        static void OnNativeResult(int requestId, int result)
        {
            Pending p;
            lock (_pending)
            {
                if (!_pending.TryGetValue(requestId, out p)) return;
                _pending.Remove(requestId);
            }
            void Finish(object _)
            {
                if (result == 1) { p.done?.Invoke(new Result(true, Loc.T("saved_gallery"))); return; }
                // izin verilmedi ya da yazılamadı: resim kaybolmasın, uygulama klasörüne kaydet
                Debug.LogWarning(result == 0 ? "iOS: Fotoğraflar izni yok, resim uygulama içine kaydediliyor."
                                             : "iOS: Fotoğraflar'a yazılamadı, resim uygulama içine kaydediliyor.");
                p.done?.Invoke(SaveLocal(p.png, p.file));
            }
            if (p.ctx != null) p.ctx.Post(Finish, null);
            else Finish(null);
        }
#endif

        /// <summary>Resmi kâğıt kenarlı, büyük boyutlu çıkar.</summary>
        public static Texture2D Render(Level level, Color32[] colors, Texture2D paint, int maxSide = 1600)
        {
            var img = level.RenderThumbnail(colors, paint, maxSide);
            int border = Mathf.RoundToInt(Mathf.Max(img.width, img.height) * 0.05f);
            int w = img.width + border * 2, h = img.height + border * 2;
            var outTex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var px = new Color32[w * h];
            Color32 paper = Theme.Paper;
            for (int i = 0; i < px.Length; i++) px[i] = paper;
            var src = img.GetPixels32();
            for (int y = 0; y < img.height; y++)
                Array.Copy(src, y * img.width, px, (y + border) * w + border, img.width);
            outTex.SetPixels32(px);
            outTex.Apply();
            UnityEngine.Object.Destroy(img);
            return outTex;
        }
    }
}
