namespace LofiBoya
{
    /// <summary>
    /// Seslendirme kalıcı olarak kaldırıldı: oyun hiçbir şeyi sesli okumaz, yönergeler ekranda yazılı ve görsel.
    /// Burada yalnızca dosya adı yardımcısı kaldı.
    /// </summary>
    public static class Speech
    {

        /// <summary>"Kırmızı" -> "kirmizi" (dosya adı için).</summary>
        public static string Slug(string s)
        {
            s = s.ToLowerInvariant().Replace('ı', 'i').Replace('ğ', 'g').Replace('ü', 'u').Replace('ş', 's').Replace('ö', 'o').Replace('ç', 'c').Replace('İ', 'i');
            var sb = new System.Text.StringBuilder();
            foreach (var ch in s) sb.Append(char.IsLetterOrDigit(ch) ? ch : '_');
            return sb.ToString();
        }
    }
}
