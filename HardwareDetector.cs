using System.Management;

namespace SubtitleGeneratorWinForms
{
    public static class HardwareDetector
    {
        public static bool HasNvidiaGpu()
        {
            try
            {
                using var searcher = new ManagementObjectSearcher("SELECT * FROM Win32_VideoController");
                foreach (var device in searcher.Get())
                {
                    string name = device["Name"]?.ToString() ?? "";
                    if (name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            catch
            {
                // Fallback nếu không truy vấn được WMI
            }
            return false;
        }

        public static string RecommendWhisperModel(string sourceLanguage)
        {
            bool hasGpu = HasNvidiaGpu();
            bool isEnglish = sourceLanguage.Equals("en", StringComparison.OrdinalIgnoreCase);

            if (hasGpu)
            {
                // Có GPU NVIDIA -> Có thể chạy model tốt hơn
                if (isEnglish)
                {
                    return "small.en";
                }
                else
                {
                    // Đối với tiếng Việt/ngôn ngữ khác trên GPU
                    return "large-v3-turbo"; // Hoặc "medium" nếu muốn tải nhẹ hơn
                }
            }
            else
            {
                // Chạy CPU thuần -> Ưu tiên tốc độ, tránh treo máy
                if (isEnglish)
                {
                    return "base.en";
                }
                else
                {
                    // Tiếng Việt trên CPU: "small" cho độ chính xác vừa đủ mà không quá chậm
                    return "small";
                }
            }
        }
    }
}
