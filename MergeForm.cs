using System.Text;

namespace SubtitleGeneratorWinForms
{
    public class MergeForm : Form
    {
        private TextBox txtOriginPath = null!;
        private TextBox txtTranslatedPath = null!;
        private TextBox txtOutputPath = null!;
        private Button btnBrowseOrigin = null!;
        private Button btnBrowseTranslated = null!;
        private Button btnBrowseOutput = null!;
        private Button btnValidate = null!;
        private Button btnMerge = null!;
        private TextBox txtLog = null!;
        private CheckBox chkWrapYoutube = null!;
        private Label lblStatus = null!;

        // Kết quả validate gần nhất
        private SrtParseResult lastOriginResult;
        private SrtParseResult lastTranslatedResult;
        private bool hasMismatchWarning;
        private bool canForceMerge;

        public MergeForm()
        {
            InitializeUI();
        }

        private void InitializeUI()
        {
            this.Text = "Merge";
            this.Size = new Size(780, 620);
            this.StartPosition = FormStartPosition.Manual;
            this.MinimumSize = new Size(640, 480);

            var panel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(12),
                RowCount = 8,
                ColumnCount = 3
            };

            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 140));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));

            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 0 origin
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 1 translated
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 2 output
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 3 options
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 4 buttons
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 5 status
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); // 6 log

            // --- Origin ---
            txtOriginPath = new TextBox { Dock = DockStyle.Fill };
            btnBrowseOrigin = new Button { Text = "Chọn...", Width = 90 };
            btnBrowseOrigin.Click += (s, e) => BrowseFile(txtOriginPath, "Chọn file SRT gốc (Origin)");

            panel.Controls.Add(new Label { Text = "File SRT Gốc:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
            panel.Controls.Add(txtOriginPath, 1, 0);
            panel.Controls.Add(btnBrowseOrigin, 2, 0);

            // --- Translated ---
            txtTranslatedPath = new TextBox { Dock = DockStyle.Fill };
            btnBrowseTranslated = new Button { Text = "Chọn...", Width = 90 };
            btnBrowseTranslated.Click += (s, e) => BrowseFile(txtTranslatedPath, "Chọn file SRT đã dịch");

            panel.Controls.Add(new Label { Text = "File SRT Dịch:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 1);
            panel.Controls.Add(txtTranslatedPath, 1, 1);
            panel.Controls.Add(btnBrowseTranslated, 2, 1);

            // --- Output ---
            txtOutputPath = new TextBox { Dock = DockStyle.Fill };
            btnBrowseOutput = new Button { Text = "Lưu...", Width = 90 };
            btnBrowseOutput.Click += BtnBrowseOutput_Click;

            panel.Controls.Add(new Label { Text = "File xuất (song ngữ):", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 2);
            panel.Controls.Add(txtOutputPath, 1, 2);
            panel.Controls.Add(btnBrowseOutput, 2, 2);

            // --- Options ---
            chkWrapYoutube = new CheckBox
            {
                Text = "Tự xuống dòng theo chuẩn YouTube (~42 ký tự/dòng, tối đa 2 dòng/phần)",
                Checked = true,
                AutoSize = true
            };
            panel.Controls.Add(chkWrapYoutube, 1, 3);
            panel.SetColumnSpan(chkWrapYoutube, 2);

            // --- Buttons ---
            btnValidate = new Button
            {
                Text = "Kiểm tra 2 file",
                Width = 140,
                Height = 36,
                BackColor = Color.LightSkyBlue
            };
            btnValidate.Click += BtnValidate_Click;

            btnMerge = new Button
            {
                Text = "Gộp phụ đề song ngữ",
                Width = 180,
                Height = 36,
                BackColor = Color.LightGreen,
                Enabled = false
            };
            btnMerge.Click += BtnMerge_Click;

            var flowBtn = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
            flowBtn.Controls.Add(btnValidate);
            flowBtn.Controls.Add(btnMerge);
            panel.Controls.Add(flowBtn, 1, 4);
            panel.SetColumnSpan(flowBtn, 2);

            // --- Status ---
            lblStatus = new Label
            {
                Text = "Chưa kiểm tra.",
                AutoSize = true,
                ForeColor = Color.DimGray
            };
            panel.Controls.Add(lblStatus, 1, 5);
            panel.SetColumnSpan(lblStatus, 2);

            // --- Log ---
            txtLog = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ScrollBars = ScrollBars.Vertical,
                ReadOnly = true,
                Font = new Font("Consolas", 9.5f),
                BackColor = Color.Black,
                ForeColor = Color.LimeGreen,
                WordWrap = true
            };
            panel.Controls.Add(txtLog, 0, 6);
            panel.SetColumnSpan(txtLog, 3);

            this.Controls.Add(panel);
        }

        private void BrowseFile(TextBox target, string title)
        {
            using var ofd = new OpenFileDialog
            {
                Title = title,
                Filter = "SRT Files|*.srt|All Files|*.*",
                CheckFileExists = true
            };
            if (ofd.ShowDialog() == DialogResult.OK)
            {
                target.Text = ofd.FileName;
                // Reset trạng thái khi đổi file
                btnMerge.Enabled = false;
                canForceMerge = false;
                hasMismatchWarning = false;
                lastOriginResult = null;
                lastTranslatedResult = null;
                lblStatus.Text = "Đã chọn file mới — hãy bấm \"Kiểm tra 2 file\".";
                lblStatus.ForeColor = Color.DimGray;
            }
        }

        private void BtnBrowseOutput_Click(object sender, EventArgs e)
        {
            using var sfd = new SaveFileDialog
            {
                Title = "Lưu file phụ đề song ngữ",
                Filter = "SRT Files|*.srt|All Files|*.*",
                FileName = SuggestOutputName(),
                OverwritePrompt = true
            };
            if (sfd.ShowDialog() == DialogResult.OK)
            {
                txtOutputPath.Text = sfd.FileName;
            }
        }

        private string SuggestOutputName()
        {
            string origin = txtOriginPath.Text.Trim();
            if (!string.IsNullOrEmpty(origin) && File.Exists(origin))
            {
                string dir = Path.GetDirectoryName(origin) ?? "";
                string name = Path.GetFileNameWithoutExtension(origin);
                return Path.Combine(dir, $"{name}_bilingual.srt");
            }
            return "subtitle_bilingual.srt";
        }

        private void Log(string msg)
        {
            txtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {msg}{Environment.NewLine}");
            txtLog.SelectionStart = txtLog.TextLength;
            txtLog.ScrollToCaret();
        }

        private void BtnValidate_Click(object sender, EventArgs e)
        {
            txtLog.Clear();
            btnMerge.Enabled = false;
            canForceMerge = false;
            hasMismatchWarning = false;
            lastOriginResult = null;
            lastTranslatedResult = null;

            string originPath = txtOriginPath.Text.Trim();
            string transPath = txtTranslatedPath.Text.Trim();

            Log("=== BẮT ĐẦU KIỂM TRA 2 FILE SRT ===");

            if (string.IsNullOrEmpty(originPath))
            {
                Log("[LỖI] Chưa chọn file SRT Gốc.");
                lblStatus.Text = "Thiếu file gốc.";
                lblStatus.ForeColor = Color.Red;
                return;
            }
            if (string.IsNullOrEmpty(transPath))
            {
                Log("[LỖI] Chưa chọn file SRT Dịch.");
                lblStatus.Text = "Thiếu file dịch.";
                lblStatus.ForeColor = Color.Red;
                return;
            }

            // Parse Origin
            Log($"Đang đọc file Gốc: {originPath}");
            lastOriginResult = SrtHelper.ParseSrtFile(originPath);
            if (!lastOriginResult.IsValidFormat)
            {
                Log($"[LỖI ĐỊNH DẠNG - GỐC] {lastOriginResult.ErrorMessage}");
                Log("→ Không cho phép gộp vì file gốc không phải SRT hợp lệ.");
                lblStatus.Text = "File gốc sai định dạng SRT — không thể gộp.";
                lblStatus.ForeColor = Color.Red;
                return;
            }
            Log($"[OK] File Gốc: {lastOriginResult.Count} câu | Bắt đầu: {SrtHelper.FormatTimestamp(lastOriginResult.FirstStart)} | Kết thúc: {SrtHelper.FormatTimestamp(lastOriginResult.LastEnd)}");

            // Parse Translated
            Log($"Đang đọc file Dịch: {transPath}");
            lastTranslatedResult = SrtHelper.ParseSrtFile(transPath);
            if (!lastTranslatedResult.IsValidFormat)
            {
                Log($"[LỖI ĐỊNH DẠNG - DỊCH] {lastTranslatedResult.ErrorMessage}");
                Log("→ Không cho phép gộp vì file dịch không phải SRT hợp lệ.");
                lblStatus.Text = "File dịch sai định dạng SRT — không thể gộp.";
                lblStatus.ForeColor = Color.Red;
                return;
            }
            Log($"[OK] File Dịch: {lastTranslatedResult.Count} câu | Bắt đầu: {SrtHelper.FormatTimestamp(lastTranslatedResult.FirstStart)} | Kết thúc: {SrtHelper.FormatTimestamp(lastTranslatedResult.LastEnd)}");

            // So sánh số câu & timespan
            bool countMatch = lastOriginResult.Count == lastTranslatedResult.Count;
            bool timeMatch =
                lastOriginResult.FirstStart == lastTranslatedResult.FirstStart &&
                lastOriginResult.LastEnd == lastTranslatedResult.LastEnd;

            // So sánh chi tiết hơn: kiểm tra từng timestamp (lấy min count)
            int minCount = Math.Min(lastOriginResult.Count, lastTranslatedResult.Count);
            int mismatchTimeCount = 0;
            for (int i = 0; i < minCount; i++)
            {
                if (lastOriginResult.Items[i].StartTime != lastTranslatedResult.Items[i].StartTime ||
                    lastOriginResult.Items[i].EndTime != lastTranslatedResult.Items[i].EndTime)
                {
                    mismatchTimeCount++;
                }
            }

            if (countMatch && timeMatch && mismatchTimeCount == 0)
            {
                Log("[KHỚP HOÀN TOÀN] Số câu và timestamp giống nhau.");
                lblStatus.Text = $"Sẵn sàng gộp — {lastOriginResult.Count} câu, timestamp khớp.";
                lblStatus.ForeColor = Color.Green;
                canForceMerge = false;
                hasMismatchWarning = false;
                btnMerge.Enabled = true;
                btnMerge.Text = "Gộp phụ đề song ngữ";
                btnMerge.BackColor = Color.LightGreen;
            }
            else
            {
                hasMismatchWarning = true;
                canForceMerge = true;
                Log("[CẢNH BÁO] Hai file không khớp hoàn toàn:");
                if (!countMatch)
                    Log($"   • Số câu khác nhau: Gốc = {lastOriginResult.Count}, Dịch = {lastTranslatedResult.Count}");
                if (!timeMatch)
                    Log($"   • Mốc đầu/cuối khác nhau.");
                if (mismatchTimeCount > 0)
                    Log($"   • Có {mismatchTimeCount}/{minCount} câu lệch timestamp từng cặp.");

                Log("→ Vẫn có thể gộp theo SỐ THỨ TỰ câu (index). Timestamp sẽ lấy từ file Gốc.");
                Log($"→ Số câu sẽ gộp: {minCount} (lấy theo số nhỏ hơn). Phần thừa sẽ bị bỏ.");

                lblStatus.Text = $"CẢNH BÁO: Không khớp — vẫn có thể gộp theo số thứ tự ({minCount} câu).";
                lblStatus.ForeColor = Color.DarkOrange;
                btnMerge.Enabled = true;
                btnMerge.Text = "Vẫn gộp theo số thứ tự";
                btnMerge.BackColor = Color.Orange;
            }

            // Gợi ý đường dẫn output nếu trống
            if (string.IsNullOrWhiteSpace(txtOutputPath.Text))
            {
                txtOutputPath.Text = SuggestOutputName();
                Log($"→ Gợi ý file xuất: {txtOutputPath.Text}");
            }

            Log("=== KẾT THÚC KIỂM TRA ===");
        }

        private void BtnMerge_Click(object sender, EventArgs e)
        {
            if (lastOriginResult == null || lastTranslatedResult == null ||
                !lastOriginResult.IsValidFormat || !lastTranslatedResult.IsValidFormat)
            {
                MessageBox.Show("Hãy bấm \"Kiểm tra 2 file\" trước và đảm bảo cả hai đều đúng định dạng SRT.",
                    "Chưa kiểm tra", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (hasMismatchWarning)
            {
                var confirm = MessageBox.Show(
                    "Hai file không khớp số câu hoặc timestamp.\n\n" +
                    $"Sẽ gộp theo số thứ tự, lấy {Math.Min(lastOriginResult.Count, lastTranslatedResult.Count)} câu (số nhỏ hơn).\n" +
                    "Timestamp dùng từ file Gốc.\n" +
                    "Phần thừa của file dài hơn sẽ bị bỏ.\n\n" +
                    "Bạn có muốn tiếp tục gộp không?",
                    "Xác nhận gộp khi không khớp",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning);

                if (confirm != DialogResult.Yes)
                {
                    Log("Người dùng hủy gộp.");
                    return;
                }
            }

            string outputPath = txtOutputPath.Text.Trim();
            if (string.IsNullOrEmpty(outputPath))
            {
                MessageBox.Show("Vui lòng chọn đường dẫn file xuất.", "Thiếu file xuất", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            try
            {
                Log("=== BẮT ĐẦU GỘP ===");
                bool wrap = chkWrapYoutube.Checked;
                var merged = SrtHelper.MergeByIndex(lastOriginResult.Items, lastTranslatedResult.Items, wrap);

                string srtContent = SrtHelper.BuildSrtString(merged, wrapForYoutube: false); // đã wrap trong MergeByIndex
                // Đảm bảo thư mục tồn tại
                string dir = Path.GetDirectoryName(outputPath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);

                File.WriteAllText(outputPath, srtContent, Encoding.UTF8);

                Log($"→ Đã gộp thành công {merged.Count} câu.");
                Log($"→ File song ngữ đã lưu: {outputPath}");
                Log("   (Dòng trên = Origin, dòng dưới = Bản dịch)");
                Log("=== HOÀN THÀNH ===");

                lblStatus.Text = $"Đã gộp {merged.Count} câu → {Path.GetFileName(outputPath)}";
                lblStatus.ForeColor = Color.Green;

                MessageBox.Show(
                    $"Gộp thành công!\n\n{merged.Count} câu song ngữ đã lưu tại:\n{outputPath}",
                    "Hoàn thành",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                Log($"[LỖI GỘP] {ex.Message}");
                lblStatus.Text = "Lỗi khi ghi file.";
                lblStatus.ForeColor = Color.Red;
                MessageBox.Show($"Lỗi khi gộp/ghi file:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
