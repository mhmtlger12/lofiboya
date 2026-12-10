using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace LofiBoya
{
    [Serializable]
    public class LevelSave
    {
        /// <summary>Her bölgenin rengi 0xRRGGBB, boyanmamışsa -1. Dizinin 0. elemanı kullanılmaz.</summary>
        public int[] colors;
        public bool done;
        public float progress;
        /// <summary>Kalemle boyanmış bölgeler (ilerleme için).</summary>
        public bool[] brushed;
        public bool hasPaint;
        /// <summary>Kalem kaplama ızgarası (bit dizisi, base64): yarım kalan bölgelerin ilerlemesi kaybolmasın.</summary>
        public string cover;
    }

    /// <summary>İlerlemeyi cihazda saklar (Application.persistentDataPath/saves).</summary>
    public static class SaveSystem
    {
        // Yol ana iş parçacığında bir kez alınır: arka plan yazımları Application API'sine dokunmasın.
        static string _dir;
        static string Dir
        {
            get
            {
                var d = _dir ??= Path.Combine(Application.persistentDataPath, "saves");
                if (!Directory.Exists(d)) Directory.CreateDirectory(d);
                return d;
            }
        }

        static string JsonPath(string key) => Path.Combine(Dir, key + ".json");
        static string ThumbPath(string key) => Path.Combine(Dir, key + ".png");

        // ---------------- Arka planda yazma ----------------
        // PNG sıkıştırma ve disk yazımı ana iş parçacığını (çizimi) dondurmasın diye arka planda yapılır.
        // Aynı resmin yazımları sırayla zincirlenir; o resmi okuyan/silen her çağrı önce bekleyen yazımı bitirir.

        static readonly Dictionary<string, Task> _pending = new();

        /// <summary>Bir resmin henüz yazılmamış en son kaydı. Arka arkaya gelen kayıtlar birleşir:
        /// yalnızca en günceli yazılır, eski büyük piksel dizileri bellekte birikmez.</summary>
        class Job
        {
            public string json; public bool hasPaint;
            public Color32[] thumb; public int tw, th;
            public Color32[] paint; public int pw, ph;
        }
        static readonly Dictionary<string, Job> _queued = new();
        static readonly object _lock = new();

        /// <summary>Kayıt: pikseller hazır verilir (doku yok). paint null ise mevcut boya dosyasına dokunulmaz
        /// (hasPaint false ise silinir). background false: hemen, bu iş parçacığında yazılır.</summary>
        public static void SaveAsync(string key, LevelSave save, Color32[] thumb, int tw, int th, Color32[] paint, int pw, int ph, bool background)
        {
            _ = Dir;   // yolu burada (ana iş parçacığı) hazırla
            var job = new Job { json = JsonUtility.ToJson(save), hasPaint = save.hasPaint, thumb = thumb, tw = tw, th = th, paint = paint, pw = pw, ph = ph };
            if (!background)
            {
                WaitPending(key);
                lock (_lock) _queued.Remove(key);
                Write(key, job);
                return;
            }
            lock (_lock)
            {
                // henüz yazılmamış bir kayıt varsa yenisiyle birleştir (yenisinde olmayan küçük resim / boya korunur)
                if (_queued.TryGetValue(key, out var old))
                {
                    if (job.thumb == null) { job.thumb = old.thumb; job.tw = old.tw; job.th = old.th; }
                    if (job.paint == null && job.hasPaint) { job.paint = old.paint; job.pw = old.pw; job.ph = old.ph; }
                }
                _queued[key] = job;
            }
            _pending.TryGetValue(key, out var prev);
            _pending[key] = prev == null || prev.IsCompleted ? Task.Run(() => RunQueued(key)) : prev.ContinueWith(_ => RunQueued(key));
        }

        static void RunQueued(string key)
        {
            Job job;
            lock (_lock)
            {
                if (!_queued.TryGetValue(key, out job)) return;   // daha yeni bir görev zaten yazdı
                _queued.Remove(key);
            }
            Write(key, job);
        }

        static void Write(string key, Job j)
        {
            try
            {
                string jp = JsonPath(key), tp = ThumbPath(key), pp = PaintPath(key);
                if (j.thumb != null) WriteAtomic(tp, Png(j.thumb, j.tw, j.th));
                if (j.paint != null && j.hasPaint) WriteAtomic(pp, Png(j.paint, j.pw, j.ph));
                else if (!j.hasPaint) DeleteWithTmp(pp);
                // JSON en son: yarıda kalan bir yazımda eski kayıt + yeni resim olur, bozuk kayıt olmaz
                WriteAtomic(jp, System.Text.Encoding.UTF8.GetBytes(j.json));
            }
            catch (Exception e) { Debug.LogWarning($"Kayıt yazılamadı {key}: {e.Message}"); }
        }

        /// <summary>Önce geçici dosyaya yazar, sonra yerine taşır: yazma ortasında uygulama kapanırsa eski dosya sağlam kalır.</summary>
        static void WriteAtomic(string path, byte[] data)
        {
            string tmp = path + ".tmp";
            // Flush(true): veri işletim sistemi tamponunda kalmasın, taşımadan önce gerçekten diske insin
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(data, 0, data.Length);
                fs.Flush(true);
            }
            if (File.Exists(path))
            {
                try { File.Replace(tmp, path, null); return; }
                catch (Exception) { File.Delete(path); }   // Replace desteklenmiyorsa: sil + taşı
            }
            File.Move(tmp, path);
        }

        /// <summary>
        /// WriteAtomic'te "eskiyi sil → yeniyi taşı" arasında uygulama kapanırsa asıl dosya yoktur ama tam yazılmış
        /// .tmp durur: okumadan önce onu yerine koy. (Asıl dosya varsa .tmp yarım kalmış bir yazımdır, dokunulmaz.)
        /// </summary>
        static string Recover(string path)
        {
            try
            {
                string tmp = path + ".tmp";
                if (!File.Exists(path) && File.Exists(tmp)) File.Move(tmp, path);
            }
            catch (Exception e) { Debug.LogWarning($"Kayıt kurtarılamadı {Path.GetFileName(path)}: {e.Message}"); }
            return path;
        }

        /// <summary>Dosyayı ve yarım kalmış yazımın .tmp'sini siler (yoksa Recover silinen kaydı geri getirirdi).</summary>
        static void DeleteWithTmp(string path)
        {
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(path + ".tmp")) File.Delete(path + ".tmp");
        }

        static byte[] Png(Color32[] px, int w, int h) =>
            ImageConversion.EncodeArrayToPNG(px, GraphicsFormat.R8G8B8A8_UNorm, (uint)w, (uint)h);

        /// <summary>Bu resmin arka planda süren yazımı varsa bitmesini bekler.</summary>
        public static void WaitPending(string key)
        {
            if (!_pending.TryGetValue(key, out var t)) return;
            try { t.Wait(); } catch (Exception e) { Debug.LogWarning(e.Message); }
            _pending.Remove(key);
        }

        /// <summary>Bütün bekleyen yazımlar (uygulama arka plana geçerken / kapanırken).</summary>
        public static void WaitAll()
        {
            foreach (var t in _pending.Values) { try { t.Wait(); } catch (Exception e) { Debug.LogWarning(e.Message); } }
            _pending.Clear();
        }

        public static LevelSave Load(string key)
        {
            WaitPending(key);
            try
            {
                var p = Recover(JsonPath(key));
                return File.Exists(p) ? JsonUtility.FromJson<LevelSave>(File.ReadAllText(p)) : null;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"Kayıt okunamadı {key}: {e.Message}");
                return null;
            }
        }

        static string PaintPath(string key) => Path.Combine(Dir, key + "_paint.png");

        public static void Save(string key, LevelSave save, Texture2D thumb, Texture2D paint = null)
        {
            WaitPending(key);
            try
            {
                lock (_lock) _queued.Remove(key);
                if (thumb != null) WriteAtomic(ThumbPath(key), thumb.EncodeToPNG());
                if (paint != null && save.hasPaint) WriteAtomic(PaintPath(key), paint.EncodeToPNG());
                else if (!save.hasPaint) DeleteWithTmp(PaintPath(key));
                WriteAtomic(JsonPath(key), System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(save)));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"Kayıt yazılamadı {key}: {e.Message}");
            }
        }

        public static void Delete(string key)
        {
            WaitPending(key);
            lock (_lock) _queued.Remove(key);
            try
            {
                DeleteWithTmp(JsonPath(key));
                DeleteWithTmp(ThumbPath(key));
                DeleteWithTmp(PaintPath(key));
            }
            catch (Exception e) { Debug.LogWarning(e.Message); }
        }

        /// <summary>Küçük resim dosyası var mı (çözmeden; liste ekranları resmi sonra tembel yükler).</summary>
        public static bool HasThumb(string key)
        {
            WaitPending(key);
            return File.Exists(Recover(ThumbPath(key)));
        }

        public static Texture2D LoadThumb(string key)
        {
            WaitPending(key);
            var p = Recover(ThumbPath(key));
            if (!File.Exists(p)) return null;
            byte[] bytes;
            try { bytes = File.ReadAllBytes(p); }
            catch (Exception e) { Debug.LogWarning($"Küçük resim okunamadı {key}: {e.Message}"); return null; }
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (tex.LoadImage(bytes, true)) return tex;
            UnityEngine.Object.Destroy(tex);   // bozuk dosya: boş dokuyu bellekte bırakma
            return null;
        }

        /// <summary>Kalem katmanı (premultiplied, sRGB baytları olduğu gibi).</summary>
        public static Texture2D LoadPaint(string key)
        {
            WaitPending(key);
            var p = Recover(PaintPath(key));
            if (!File.Exists(p)) return null;
            byte[] bytes;
            try { bytes = File.ReadAllBytes(p); }
            catch (Exception e) { Debug.LogWarning($"Boya katmanı okunamadı {key}: {e.Message}"); return null; }
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
            if (tex.LoadImage(bytes, false)) return tex;
            UnityEngine.Object.Destroy(tex);
            return null;
        }

        /// <summary>Toplanan yıldızlar (boyama bitirme ve öğrenme oyunları).</summary>
        public static int Stars
        {
            get => PlayerPrefs.GetInt("stars", 0);
            set { PlayerPrefs.SetInt("stars", Mathf.Max(0, value)); PlayerPrefs.Save(); }
        }

        // ---------------- Boyama günleri koleksiyonu ("7 gün boyadın!") ----------------
        // Üst üste gün serisi yerine toplam gün: ara vermek hiçbir şeyi kaybettirmez (okul öncesi için baskısız).

        static int Today => (int)(DateTime.Now.Date - new DateTime(2024, 1, 1)).TotalDays;

        /// <summary>Şimdiye kadar boyama yapılan gün sayısı. Hiç azalmaz.</summary>
        public static int DaysColored
        {
            get
            {
                // eski sürümden geçiş: gün serisi kaydı varsa koleksiyon oradan başlar
                if (!PlayerPrefs.HasKey("daysColored") && PlayerPrefs.HasKey("lastDay"))
                    PlayerPrefs.SetInt("daysColored", Mathf.Max(1, PlayerPrefs.GetInt("streak", 1)));
                return PlayerPrefs.GetInt("daysColored", 0);
            }
        }

        public static bool PlayedToday => PlayerPrefs.GetInt("lastDay", -10) == Today;

        /// <summary>Bugün boyadı say. Yeni bir günse koleksiyona bir gün eklenir ve true döner.</summary>
        public static bool RecordPlay()
        {
            int today = Today, last = PlayerPrefs.GetInt("lastDay", -10);
            if (last == today) return false;
            int days = DaysColored + 1;
            PlayerPrefs.SetInt("daysColored", days);
            PlayerPrefs.SetInt("lastDay", today);
            PlayerPrefs.Save();
            return true;
        }

        /// <summary>Sayılı mod (1-5) açık mı.</summary>
        public static bool NumberMode
        {
            get => PlayerPrefs.GetInt("numbers", 0) == 1;
            set { PlayerPrefs.SetInt("numbers", value ? 1 : 0); PlayerPrefs.Save(); }
        }

        public static int ToolIndex
        {
            get => PlayerPrefs.GetInt("tool", 0);
            set { PlayerPrefs.SetInt("tool", value); PlayerPrefs.Save(); }
        }

        public static int BrushSize
        {
            get => PlayerPrefs.GetInt("brushSize", 1);
            set { PlayerPrefs.SetInt("brushSize", value); PlayerPrefs.Save(); }
        }

        public static bool MusicOn
        {
            get => PlayerPrefs.GetInt("music", 1) == 1;
            set { PlayerPrefs.SetInt("music", value ? 1 : 0); PlayerPrefs.Save(); }
        }

        /// <summary>Çocuğun nota düğmesiyle seçtiği "sessiz" durak (ebeveynin müzik ayarından ayrı).</summary>
        public static bool MusicHush
        {
            get => PlayerPrefs.GetInt("musicHush", 0) == 1;
            set { PlayerPrefs.SetInt("musicHush", value ? 1 : 0); PlayerPrefs.Save(); }
        }

        /// <summary>Müzik çalmalı mı: ebeveyn açık bıraktı ve çocuk sessize almadı.</summary>
        public static bool MusicPlaying => MusicOn && !MusicHush;

        public static bool SoundOn
        {
            get => PlayerPrefs.GetInt("sound", 1) == 1;
            set { PlayerPrefs.SetInt("sound", value ? 1 : 0); PlayerPrefs.Save(); }
        }

        /// <summary>Kalem çizgilerin dışına taşmasın (küçükler için açık). Kapalıysa çocuk çizgiye kendisi uyar.</summary>
        public static bool PencilStaysInside
        {
            get => PlayerPrefs.GetInt("pencilInside", 1) == 1;
            set { PlayerPrefs.SetInt("pencilInside", value ? 1 : 0); PlayerPrefs.Save(); }
        }

        /// <summary>Mola hatırlatıcısı: kaç dakikada bir (0 = kapalı).</summary>
        public static int BreakMinutes
        {
            get => PlayerPrefs.GetInt("breakMin", 0);
            set { PlayerPrefs.SetInt("breakMin", value); PlayerPrefs.Save(); }
        }

        /// <summary>Çocuğun yaş grubu: 0 = 3–4, 1 = 5–6, 2 = 7+ (galerinin açılış sekmesi, sayma oyununun başlangıcı).</summary>
        public static int AgeBand
        {
            // bozuk/eski değer AgeLabels[AgeBand] gibi dizilerde taşmasın
            get => Mathf.Clamp(PlayerPrefs.GetInt("ageBand", 0), 0, AgeLabels.Length - 1);
            set { PlayerPrefs.SetInt("ageBand", Mathf.Clamp(value, 0, AgeLabels.Length - 1)); PlayerPrefs.Save(); }
        }

        /// <summary>Sayılar oyununun seviyesi (yaş grubu değişince o yaşın başlangıcına döner).</summary>
        public static int CountLevel
        {
            get => PlayerPrefs.GetInt("countAge", -1) == AgeBand ? PlayerPrefs.GetInt("countLevel", AgeBand * 4) : AgeBand * 4;
            set
            {
                PlayerPrefs.SetInt("countLevel", Mathf.Max(0, value));
                PlayerPrefs.SetInt("countAge", AgeBand);
                PlayerPrefs.Save();
            }
        }

        public static readonly string[] AgeLabels = { "3–4", "5–6", "7+" };

        /// <summary>Yaş ilk açılışta ebeveyne soruldu mu.</summary>
        public static bool AgeAsked
        {
            get => PlayerPrefs.HasKey("ageBand");
        }

        /// <summary>Öğrenme oyunlarında kaç seçenek: 3–4 yaş 2, 5–6 yaş 3, 7+ yaş 4.</summary>
        public static int OptionCount => 2 + Mathf.Clamp(AgeBand, 0, 2);

        /// <summary>Sakin mod: konfeti, süzülen süsler ve sallanmalar kapalı (hassas çocuklar için).</summary>
        public static bool CalmMode
        {
            get => PlayerPrefs.GetInt("calm", 0) == 1;
            set { PlayerPrefs.SetInt("calm", value ? 1 : 0); PlayerPrefs.Save(); }
        }

        /// <summary>Kolay yazma: parmağı sürüklemekte zorlanan çocuk için tahtaya dokununca sıradaki çizgi kendiliğinden çizilir.</summary>
        public static bool EasyTrace
        {
            get => PlayerPrefs.GetInt("easyTrace", 0) == 1;
            set { PlayerPrefs.SetInt("easyTrace", value ? 1 : 0); PlayerPrefs.Save(); }
        }

        /// <summary>Solak çocuk: dokunmatik kalem ucu parmağın sağ önüne kayar.</summary>
        public static bool LeftHanded
        {
            get => PlayerPrefs.GetInt("leftHanded", 0) == 1;
            set { PlayerPrefs.SetInt("leftHanded", value ? 1 : 0); PlayerPrefs.Save(); }
        }

        /// <summary>Kar yağışı süsü. Ebeveyn hiç seçmediyse kış aylarında (Aralık–Şubat) kendiliğinden açık.</summary>
        public static bool SnowOn
        {
            get
            {
                int v = PlayerPrefs.GetInt("snow", -1);
                if (v >= 0) return v == 1;
                int m = DateTime.Now.Month;
                return m == 12 || m <= 2;
            }
            set { PlayerPrefs.SetInt("snow", value ? 1 : 0); PlayerPrefs.Save(); }
        }

        /// <summary>Sınıf modu: ortak tablette yıldız/seri bildirimlerini ve dış galeriye fotoğraf kaydını gizler.</summary>
        public static bool ClassroomMode
        {
            get => PlayerPrefs.GetInt("classroomMode", 0) == 1;
            set { PlayerPrefs.SetInt("classroomMode", value ? 1 : 0); PlayerPrefs.Save(); }
        }

        /// <summary>KVKK silme hakkı / sınıf tableti sıfırlama: tüm çizimler, ilerleme, yıldızlar ve rapor verisi silinir.</summary>
        public static void ClearAllData()
        {
            WaitAll();
            lock (_lock) _queued.Clear();
            try
            {
                if (Directory.Exists(Dir))
                {
                    foreach (var f in Directory.GetFiles(Dir)) File.Delete(f);
                }
            }
            catch (Exception e) { Debug.LogWarning("Kayıtlar silinemedi: " + e.Message); }
            // Galeriye kaydedilemeyen resimlerin düştüğü yerel klasör (PhotoSaver) de çocuk çizimidir
            try
            {
                var local = Path.Combine(Application.persistentDataPath, PhotoSaver.LocalFolder);
                if (Directory.Exists(local)) Directory.Delete(local, true);
            }
            catch (Exception e) { Debug.LogWarning("Yerel resimler silinemedi: " + e.Message); }
            // iOS'ta Fotoğraflar'a aktarım için yazılan geçici resimler (normalde aktarım bitince silinir;
            // uygulama tam o sırada kapandıysa kalmış olabilir)
            try
            {
                var cache = Application.temporaryCachePath;
                if (Directory.Exists(cache))
                    foreach (var f in Directory.GetFiles(cache, "LofiBoya_*.png")) File.Delete(f);
            }
            catch (Exception e) { Debug.LogWarning("Geçici resimler silinemedi: " + e.Message); }

            // Dil ve erişilebilirlik tercihlerini koru; çocuk kullanım verilerini tamamen temizle
            string keepLang = PlayerPrefs.GetString("lang", "auto");
            int keepMusic = PlayerPrefs.GetInt("music", 1);
            int keepSound = PlayerPrefs.GetInt("sound", 1);
            int keepHaptics = PlayerPrefs.GetInt("haptics", 1);
            int keepCalm = PlayerPrefs.GetInt("calm", 0);
            int keepColor = PlayerPrefs.GetInt("colorAssist", 0);
            int keepInside = PlayerPrefs.GetInt("pencilInside", 1);
            int keepEasyTrace = PlayerPrefs.GetInt("easyTrace", 0);
            int keepLeft = PlayerPrefs.GetInt("leftHanded", 0);
            int keepBreak = PlayerPrefs.GetInt("breakMin", 0);
            int keepAge = PlayerPrefs.GetInt("ageBand", 0);
            bool hadAge = PlayerPrefs.HasKey("ageBand");
            int keepClass = PlayerPrefs.GetInt("classroomMode", 0);
            int keepSnow = PlayerPrefs.GetInt("snow", -1);
            int keepTrack = PlayerPrefs.GetInt("track", 0);
            int keepHush = PlayerPrefs.GetInt("musicHush", 0);

            PlayerPrefs.DeleteAll();
            PlayerPrefs.SetString("lang", keepLang);
            PlayerPrefs.SetInt("music", keepMusic);
            PlayerPrefs.SetInt("sound", keepSound);
            PlayerPrefs.SetInt("haptics", keepHaptics);
            PlayerPrefs.SetInt("calm", keepCalm);
            PlayerPrefs.SetInt("colorAssist", keepColor);
            PlayerPrefs.SetInt("pencilInside", keepInside);
            PlayerPrefs.SetInt("easyTrace", keepEasyTrace);
            PlayerPrefs.SetInt("leftHanded", keepLeft);
            PlayerPrefs.SetInt("breakMin", keepBreak);
            if (hadAge) PlayerPrefs.SetInt("ageBand", keepAge);
            PlayerPrefs.SetInt("classroomMode", keepClass);
            if (keepSnow >= 0) PlayerPrefs.SetInt("snow", keepSnow);
            PlayerPrefs.SetInt("track", keepTrack);
            PlayerPrefs.SetInt("musicHush", keepHush);
            PlayerPrefs.Save();
        }

        /// <summary>Renk körü desteği: boya kalemlerinin üstünde her renge özel küçük bir işaret.</summary>
        public static bool ColorAssist
        {
            get => PlayerPrefs.GetInt("colorAssist", 0) == 1;
            set { PlayerPrefs.SetInt("colorAssist", value ? 1 : 0); PlayerPrefs.Save(); }
        }

        /// <summary>Kaydı olan bütün resimler (en yeni önce): "grup_id" anahtarları.</summary>
        public static List<string> SavedKeys()
        {
            WaitAll();
            var list = new List<(string key, DateTime time)>();
            try
            {
                foreach (var f in Directory.GetFiles(Dir, "*.png"))
                {
                    var name = Path.GetFileNameWithoutExtension(f);
                    if (name.EndsWith("_paint")) continue;
                    list.Add((name, File.GetLastWriteTimeUtc(f)));
                }
            }
            catch (Exception e) { Debug.LogWarning(e.Message); }
            list.Sort((a, b) => b.time.CompareTo(a.time));
            return list.ConvertAll(e => e.key);
        }

        /// <summary>Yeni serbest çizim için kullanılmamış bir sayfa adı.</summary>
        public static string NewBlankId()
        {
            int n = PlayerPrefs.GetInt("blankCounter", 0) + 1;
            PlayerPrefs.SetInt("blankCounter", n);
            PlayerPrefs.Save();
            return Level.BlankId + "-" + n;
        }

        public static int PaletteIndex
        {
            get => PlayerPrefs.GetInt("palette", 0);
            set { PlayerPrefs.SetInt("palette", value); PlayerPrefs.Save(); }
        }
    }
}
