using System.Text;
using System.Text.RegularExpressions;

namespace SubtitleGeneratorWinForms
{
    /// <summary>
    /// Kết quả kiểm tra / parse một file SRT.
    /// </summary>
    public class SrtParseResult
    {
        public bool IsValidFormat { get; set; }
        public string ErrorMessage { get; set; } = "";
        public List<SrtItem> Items { get; set; } = new();
        public int Count => Items.Count;
        public TimeSpan FirstStart => Items.Count > 0 ? Items[0].StartTime : TimeSpan.Zero;
        public TimeSpan LastEnd => Items.Count > 0 ? Items[^1].EndTime : TimeSpan.Zero;
    }

    /// <summary>
    /// Các hàm dùng chung để parse, build, wrap SRT.
    /// </summary>
    public static class SrtHelper
    {
        // YouTube khuyến nghị ~42 ký tự/dòng, tối đa 2 dòng.
        // Dùng 42 để an toàn trên hầu hết độ phân giải ngang.
        public const int MaxCharsPerLine = 42;
        public const int MaxLines = 2;

        /// <summary>
        /// Xuống dòng thông minh theo từ, phù hợp tỉ lệ ngang YouTube.
        /// </summary>
        public static string WrapTextForYoutube(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return text ?? "";

            // Giữ nguyên nếu đã có xuống dòng và không quá dài
            text = text.Replace("\r\n", "\n").Replace("\r", "\n").Trim();
            var existingLines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            // Nếu đã ≤ 2 dòng và mỗi dòng ≤ MaxCharsPerLine → giữ nguyên
            if (existingLines.Length <= MaxLines && existingLines.All(l => l.Length <= MaxCharsPerLine))
                return string.Join("\n", existingLines);

            // Gộp lại thành 1 chuỗi rồi wrap lại
            string flat = string.Join(" ", existingLines);
            return WrapPlainText(flat);
        }

        private static string WrapPlainText(string text)
        {
            if (text.Length <= MaxCharsPerLine)
                return text;

            var words = text.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            var lines = new List<string>();
            var current = new StringBuilder();

            foreach (var word in words)
            {
                if (current.Length == 0)
                {
                    current.Append(word);
                    continue;
                }

                if (current.Length + 1 + word.Length <= MaxCharsPerLine)
                {
                    current.Append(' ').Append(word);
                }
                else
                {
                    lines.Add(current.ToString());
                    current.Clear();
                    current.Append(word);

                    // Đã đủ MaxLines → gộp phần còn lại vào dòng cuối
                    if (lines.Count >= MaxLines - 1)
                    {
                        // Phần còn lại (kể cả word hiện tại) sẽ nằm ở dòng cuối
                        var remaining = new StringBuilder(current.ToString());
                        int idx = Array.IndexOf(words, word);
                        for (int i = idx + 1; i < words.Length; i++)
                        {
                            remaining.Append(' ').Append(words[i]);
                        }
                        lines.Add(remaining.ToString().Trim());
                        current.Clear();
                        break;
                    }
                }
            }

            if (current.Length > 0)
                lines.Add(current.ToString());

            // Nếu vô tình > MaxLines (trường hợp từ cực dài), cắt bớt
            if (lines.Count > MaxLines)
            {
                var last = string.Join(" ", lines.Skip(MaxLines - 1));
                lines = lines.Take(MaxLines - 1).ToList();
                lines.Add(last);
            }

            return string.Join("\n", lines);
        }

        public static string FormatTimestamp(TimeSpan ts)
        {
            return $"{ts.Hours:D2}:{ts.Minutes:D2}:{ts.Seconds:D2},{ts.Milliseconds:D3}";
        }

        public static string BuildSrtString(List<SrtItem> items, bool wrapForYoutube = true)
        {
            var sb = new StringBuilder();
            foreach (var item in items)
            {
                sb.AppendLine(item.Index.ToString());
                sb.AppendLine($"{FormatTimestamp(item.StartTime)} --> {FormatTimestamp(item.EndTime)}");
                string text = wrapForYoutube ? WrapTextForYoutube(item.Text) : item.Text;
                sb.AppendLine(text);
                sb.AppendLine();
            }
            return sb.ToString().TrimEnd() + Environment.NewLine;
        }

        /// <summary>
        /// Parse file SRT. Trả về IsValidFormat = false nếu sai cấu trúc cơ bản.
        /// </summary>
        public static SrtParseResult ParseSrtFile(string path)
        {
            var result = new SrtParseResult();

            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                result.ErrorMessage = "File không tồn tại.";
                return result;
            }

            try
            {
                string content = File.ReadAllText(path, Encoding.UTF8);
                return ParseSrtContent(content);
            }
            catch (Exception ex)
            {
                result.ErrorMessage = $"Lỗi đọc file: {ex.Message}";
                return result;
            }
        }

        /// <summary>
        /// Parse nội dung SRT từ chuỗi.
        /// </summary>
        public static SrtParseResult ParseSrtContent(string content)
        {
            var result = new SrtParseResult();

            if (string.IsNullOrWhiteSpace(content))
            {
                result.ErrorMessage = "Nội dung rỗng.";
                return result;
            }

            try
            {
                var blocks = Regex.Split(content.Replace("\r\n", "\n").Replace("\r", "\n").Trim(),
                    @"\n\s*\n");

                int expectedIndex = 1;
                var timeRegex = new Regex(
                    @"^(\d{2}):(\d{2}):(\d{2})[,.](\d{3})\s*-->\s*(\d{2}):(\d{2}):(\d{2})[,.](\d{3})",
                    RegexOptions.Compiled);

                foreach (var block in blocks)
                {
                    var lines = block.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    if (lines.Length < 2)
                        continue;

                    int index = expectedIndex;
                    int timeLineIdx = 0;
                    if (int.TryParse(lines[0], out int parsedIdx))
                    {
                        index = parsedIdx;
                        timeLineIdx = 1;
                    }

                    if (timeLineIdx >= lines.Length)
                        continue;

                    var timeMatch = timeRegex.Match(lines[timeLineIdx]);
                    if (!timeMatch.Success)
                        continue;

                    var start = new TimeSpan(0,
                        int.Parse(timeMatch.Groups[1].Value),
                        int.Parse(timeMatch.Groups[2].Value),
                        int.Parse(timeMatch.Groups[3].Value),
                        int.Parse(timeMatch.Groups[4].Value));
                    var end = new TimeSpan(0,
                        int.Parse(timeMatch.Groups[5].Value),
                        int.Parse(timeMatch.Groups[6].Value),
                        int.Parse(timeMatch.Groups[7].Value),
                        int.Parse(timeMatch.Groups[8].Value));

                    string text = string.Join("\n", lines.Skip(timeLineIdx + 1)).Trim();

                    result.Items.Add(new SrtItem
                    {
                        Index = index,
                        StartTime = start,
                        EndTime = end,
                        Text = text
                    });
                    expectedIndex++;
                }

                if (result.Items.Count == 0)
                {
                    result.ErrorMessage = "Không tìm thấy câu thoại SRT hợp lệ nào (thiếu timestamp hoặc cấu trúc sai).";
                    return result;
                }

                result.IsValidFormat = true;
                return result;
            }
            catch (Exception ex)
            {
                result.ErrorMessage = $"Lỗi parse nội dung: {ex.Message}";
                return result;
            }
        }

        /// <summary>
        /// Merge 2 list theo số thứ tự (index). Dùng timestamp của origin.
        /// Text = origin + "\n" + translated.
        /// Nếu số câu khác nhau → lấy theo Min, phần thừa bỏ.
        /// </summary>
        public static List<SrtItem> MergeByIndex(List<SrtItem> origin, List<SrtItem> translated, bool wrapForYoutube = true)
        {
            int count = Math.Min(origin.Count, translated.Count);
            var merged = new List<SrtItem>(count);

            for (int i = 0; i < count; i++)
            {
                string oriText = origin[i].Text.Trim();
                string transText = translated[i].Text.Trim();

                // Mỗi phần có thể đã wrap; ghép 2 phần, mỗi phần tối đa 2 dòng → tổng có thể 4 dòng.
                // YouTube vẫn chấp nhận 2-3 dòng song ngữ; giữ nguyên và chỉ wrap từng phần.
                if (wrapForYoutube)
                {
                    oriText = WrapTextForYoutube(oriText);
                    transText = WrapTextForYoutube(transText);
                }

                string combined = string.IsNullOrEmpty(transText)
                    ? oriText
                    : (string.IsNullOrEmpty(oriText) ? transText : oriText + "\n" + transText);

                merged.Add(new SrtItem
                {
                    Index = i + 1,
                    StartTime = origin[i].StartTime,
                    EndTime = origin[i].EndTime,
                    Text = combined
                });
            }

            return merged;
        }
    }
}
