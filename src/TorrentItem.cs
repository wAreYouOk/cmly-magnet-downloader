using System;

namespace MagnetDownloader
{
    public class TorrentItem
    {
        public string Hash;
        public string Title;
        public long SizeBytes;
        public string Source;
        public int Seeders = -1;          // -1 = 未知
        public int Leechers = -1;         // -1 = 未知
        public DateTime? Added;

        public string SizeText
        {
            get
            {
                double b = SizeBytes;
                if (b >= 1024L * 1024 * 1024 * 1024) return (b / (1024L * 1024 * 1024 * 1024)).ToString("0.##") + " TB";
                if (b >= 1024L * 1024 * 1024) return (b / (1024L * 1024 * 1024)).ToString("0.##") + " GB";
                if (b >= 1024 * 1024) return (b / (1024 * 1024)).ToString("0.#") + " MB";
                if (b >= 1024) return (b / 1024).ToString("0") + " KB";
                return b + " B";
            }
        }

        public string Magnet
        {
            get { return "magnet:?xt=urn:btih:" + Hash + "&dn=" + Uri.EscapeDataString(Title ?? ""); }
        }
    }
}
