using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DotNetEnv;
using Whisper.net;
using Whisper.net.Ggml;

namespace SubtitleGeneratorWinForms
{
    public class SrtItem
    {
        public int Index { get; set; }
        public TimeSpan StartTime { get; set; }
        public TimeSpan EndTime { get; set; }
        public string Text { get; set; } = "";
    }

    public class MainForm : Form
    {
        // Timeout dài hơn cho request dịch (chunk lớn có thể mất 3-5 phút)
        private static readonly HttpClient HttpClient = new()
        {
            Timeout = TimeSpan.FromMinutes(5)
        };

        // Biến UI
        private RadioButton rdoLocalFile = null!;
        private RadioButton rdoYoutube = null!;
        private TextBox txtInputPath = null!;
        private Button btnBrowse = null!;

        private ComboBox cboModels = null!;
        private ComboBox cboWhisperModels = null!;
        private Button btnRecommendWhisper = null!;
        private Button btnRefreshModels = null!;

        private TextBox txtSourceLang = null!;
        private TextBox txtTargetLang = null!;
        private TextBox txtVideoContext = null!;
        private TextBox txtCustomPrompt = null!;

        private TextBox txtLog = null!;
        private Button btnStart = null!;
        private Button btnContinue = null!;
        private ProgressBar progressBar = null!;
        private Label lblProgressStatus = null!;

        private string loadedApiKey = "";

        // ===== Trạng thái Resume / Pause khi hết Quota =====
        private bool isPausedForQuota = false;
        private List<SrtItem> pendingSubtitles = null;          // Toàn bộ list gốc từ Whisper
        private string pendingTranslateFile = null;             // Đường dẫn file .vi.srt đang ghi
        private string pendingTargetLang = null;
        private string pendingContext = null;
        private string pendingCustomPrompt = null;
        private string pendingApiKey = null;
        private HashSet<string> exhaustedModels = new(StringComparer.OrdinalIgnoreCase);

        // Cache danh sách model Gemini (tránh gọi API mỗi lần mở app)
        private static string ModelsCachePath =>
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "gemini_models_cache.json");

        public MainForm()
        {
            InitializeComponentUI();
            LoadEnvKey();
        }

        private void LoadEnvKey()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string envInBase = Path.Combine(baseDir, ".env");
            string envInProject = Path.Combine(baseDir, "..", "..", "..", ".env");

            if (File.Exists(envInBase)) Env.Load(envInBase);
            else if (File.Exists(envInProject)) Env.Load(envInProject);
            else Env.Load();

            loadedApiKey = (Environment.GetEnvironmentVariable("GEMINI_API_KEY") ?? "").Trim();
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ApplyRecommendedWhisperModel();
            if (!string.IsNullOrEmpty(loadedApiKey))
            {
                // Ưu tiên load từ cache; chỉ gọi API khi chưa có file cache
                if (!TryLoadModelsFromCache())
                {
                    await FetchModelsAsync();
                }
            }
            else
            {
                Log("[CẢNH BÁO]: Chưa tìm thấy API_KEY trong file .env!");
            }
        }

        private void InitializeComponentUI()
        {
            this.Text = "Translate";
            this.Size = new Size(850, 760);
            // Khi nhúng trong ShellForm: không tự center; Shell quyết định cửa sổ chính
            this.StartPosition = FormStartPosition.Manual;
            this.AutoScroll = true; // Tránh mất control khi cửa sổ nhỏ

            var panel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(15),
                RowCount = 10,
                ColumnCount = 3
            };

            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));

            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 0. Nguồn
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 1. Đường dẫn
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 2. Gemini Model
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 3. Whisper Model
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 4. Ngôn ngữ
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 5. Ngữ cảnh
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 6. Custom Prompt
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 52)); // 7. Nút Bắt đầu + Tiếp tục (cố định để luôn thấy)
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 48)); // 8. Progress Bar
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100f)); // 9. Log

            // 1. Chế độ Nguồn
            rdoLocalFile = new RadioButton { Text = "File Local (Audio/Video)", Checked = true, AutoSize = true };
            rdoYoutube = new RadioButton { Text = "Link YouTube", AutoSize = true };
            rdoLocalFile.CheckedChanged += (s, e) => btnBrowse.Enabled = rdoLocalFile.Checked;

            var flowSource = new FlowLayoutPanel { AutoSize = true };
            flowSource.Controls.Add(rdoLocalFile);
            flowSource.Controls.Add(rdoYoutube);

            panel.Controls.Add(new Label { Text = "Nguồn:", AutoSize = true }, 0, 0);
            panel.Controls.Add(flowSource, 1, 0);

            // 2. Đường dẫn / Link
            txtInputPath = new TextBox { Dock = DockStyle.Fill };
            btnBrowse = new Button { Text = "Chọn File...", Width = 90 };
            btnBrowse.Click += BtnBrowse_Click;

            panel.Controls.Add(new Label { Text = "Đường dẫn / URL:", AutoSize = true }, 0, 1);
            panel.Controls.Add(txtInputPath, 1, 1);
            panel.Controls.Add(btnBrowse, 2, 1);

            // 3. Chọn Gemini Model
            cboModels = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
            btnRefreshModels = new Button { Text = "Tải lại Model", Width = 90 };
            btnRefreshModels.Click += async (s, e) => await FetchModelsAsync();

            panel.Controls.Add(new Label { Text = "Gemini Model:", AutoSize = true }, 0, 2);
            panel.Controls.Add(cboModels, 1, 2);
            panel.Controls.Add(btnRefreshModels, 2, 2);

            // Whisper model
            AddWhisperControls(panel);

            // 4. Ngôn ngữ Gốc / Đích
            txtSourceLang = new TextBox { Text = "en", Width = 80 };
            txtTargetLang = new TextBox { Text = "vi", Width = 80 };

            var flowLang = new FlowLayoutPanel { AutoSize = true };
            flowLang.Controls.Add(new Label { Text = "Ngôn ngữ gốc:", AutoSize = true });
            flowLang.Controls.Add(txtSourceLang);
            flowLang.Controls.Add(new Label { Text = " Ngôn ngữ dịch:", AutoSize = true });
            flowLang.Controls.Add(txtTargetLang);

            panel.Controls.Add(flowLang, 1, 4);

            // 5. Ngữ cảnh
            txtVideoContext = new TextBox { Dock = DockStyle.Fill, Text = "Video chuyên ngành IT, lập trình C#" };
            panel.Controls.Add(new Label { Text = "Ngữ cảnh Video:", AutoSize = true }, 0, 5);
            panel.Controls.Add(txtVideoContext, 1, 5);

            // 6. Prompt Tùy chỉnh
            txtCustomPrompt = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                Height = 50,
                Text = "Hãy đóng vai một dịch giả phụ đề chuyên nghiệp."
            };
            panel.Controls.Add(new Label { Text = "Custom Prompt:", AutoSize = true }, 0, 6);
            panel.Controls.Add(txtCustomPrompt, 1, 6);

            // 7. Nút Bắt đầu + Tiếp tục (KHÔNG dùng Dock=Fill trong FlowLayout — sẽ làm hàng cao = 0)
            btnStart = new Button
            {
                Text = "BẮT ĐẦU TẠO PHỤ ĐỀ",
                Width = 280,
                Height = 40,
                BackColor = Color.LightGreen,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Margin = new Padding(0, 4, 8, 4)
            };
            btnStart.Click += BtnStart_Click;

            btnContinue = new Button
            {
                Text = "▶ TIẾP TỤC DỊCH (sau khi đổi Model)",
                Width = 320,
                Height = 40,
                BackColor = Color.Orange,
                FlatStyle = FlatStyle.Flat,
                Enabled = false,
                Visible = true,
                Cursor = Cursors.Hand,
                Margin = new Padding(0, 4, 0, 4)
            };
            btnContinue.Click += BtnContinue_Click;

            var flowButtons = new FlowLayoutPanel
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Padding = new Padding(0)
            };
            flowButtons.Controls.Add(btnStart);
            flowButtons.Controls.Add(btnContinue);

            panel.Controls.Add(flowButtons, 1, 7);
            panel.SetColumnSpan(flowButtons, 2);

            // 8. Thanh trạng thái / Progress Bar
            var progressContainer = new Panel { Dock = DockStyle.Fill, Height = 42, Margin = new Padding(0, 8, 0, 8) };
            progressBar = new ProgressBar
            {
                Dock = DockStyle.Bottom,
                Height = 20,
                Minimum = 0,
                Maximum = 100,
                Value = 0,
                Style = ProgressBarStyle.Continuous
            };
            lblProgressStatus = new Label
            {
                Text = "Sẵn sàng.",
                Dock = DockStyle.Top,
                Height = 18,
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleLeft
            };
            progressContainer.Controls.Add(progressBar);
            progressContainer.Controls.Add(lblProgressStatus);

            panel.Controls.Add(progressContainer, 0, 8);
            panel.SetColumnSpan(progressContainer, 3);

            // 9. Khung Log
            txtLog = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ScrollBars = ScrollBars.Vertical,
                WordWrap = true,
                ReadOnly = true,
                Font = new Font("Consolas", 9.5f),
                BackColor = Color.Black,
                ForeColor = Color.LimeGreen
            };
            panel.Controls.Add(txtLog, 0, 9);
            panel.SetColumnSpan(txtLog, 3);

            this.Controls.Add(panel);
        }

        private void AddWhisperControls(TableLayoutPanel panel)
        {
            cboWhisperModels = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };

            cboWhisperModels.Items.AddRange(new object[] {
                "tiny", "tiny.en",
                "base", "base.en",
                "small", "small.en",
                "medium", "medium.en",
                "large-v3-turbo", "large-v3"
            });
            cboWhisperModels.SelectedItem = "base";

            btnRecommendWhisper = new Button { Text = "⚡ Gợi ý Model", Width = 110 };
            btnRecommendWhisper.Click += (s, e) => ApplyRecommendedWhisperModel();

            var flowWhisper = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
            flowWhisper.Controls.Add(cboWhisperModels);
            flowWhisper.Controls.Add(btnRecommendWhisper);

            panel.Controls.Add(new Label { Text = "Whisper Model:", AutoSize = true }, 0, 3);
            panel.Controls.Add(flowWhisper, 1, 3);
        }

        private void ApplyRecommendedWhisperModel()
        {
            string lang = txtSourceLang.Text.Trim();
            string recommended = HardwareDetector.RecommendWhisperModel(lang);

            if (cboWhisperModels.Items.Contains(recommended))
            {
                cboWhisperModels.SelectedItem = recommended;
            }
            else
            {
                cboWhisperModels.Items.Add(recommended);
                cboWhisperModels.SelectedItem = recommended;
            }

            bool hasGpu = HardwareDetector.HasNvidiaGpu();
            string deviceType = hasGpu ? "GPU (NVIDIA)" : "CPU";

            Log($"-> [GỢI Ý TỐI ƯU]: Đã chọn model '{recommended}' (Phát hiện: {deviceType} | Ngôn ngữ: '{lang}').");
        }

        /// <summary>
        /// Thử load danh sách model từ file cache. Trả về true nếu load thành công.
        /// </summary>
        private bool TryLoadModelsFromCache()
        {
            try
            {
                if (!File.Exists(ModelsCachePath))
                    return false;

                string json = File.ReadAllText(ModelsCachePath);
                var models = JsonSerializer.Deserialize<List<string>>(json);
                if (models == null || models.Count == 0)
                    return false;

                cboModels.Items.Clear();
                exhaustedModels.Clear();
                foreach (var m in models)
                {
                    if (!string.IsNullOrWhiteSpace(m))
                        cboModels.Items.Add(m.Trim());
                }

                if (cboModels.Items.Count == 0)
                    return false;

                SelectDefaultModel();              
                return true;
            }
            catch (Exception ex)
            {
                Log($"[CẢNH BÁO]: Không đọc được cache model: {ex.Message}. Sẽ tải mới từ API.");
                return false;
            }
        }

        /// <summary>
        /// Lưu danh sách model hợp lệ vào file cache.
        /// </summary>
        private void SaveModelsToCache(IEnumerable<string> models)
        {
            try
            {
                var list = models
                    .Where(m => !string.IsNullOrWhiteSpace(m))
                    .Select(m => m.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                string json = JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(ModelsCachePath, json);                
            }
            catch (Exception ex)
            {
                Log($"[CẢNH BÁO]: Không lưu được cache model: {ex.Message}");
            }
        }

        /// <summary>
        /// Xóa một model khỏi file cache (khi hết quota / limited).
        /// </summary>
        private void RemoveModelFromCache(string modelName)
        {
            try
            {
                if (!File.Exists(ModelsCachePath))
                    return;

                string json = File.ReadAllText(ModelsCachePath);
                var models = JsonSerializer.Deserialize<List<string>>(json) ?? new List<string>();
                int removed = models.RemoveAll(m =>
                    string.Equals(m?.Trim(), modelName?.Trim(), StringComparison.OrdinalIgnoreCase));

                if (removed > 0)
                {
                    string newJson = JsonSerializer.Serialize(models, new JsonSerializerOptions { WriteIndented = true });
                    File.WriteAllText(ModelsCachePath, newJson);
                    Log($"-> Đã xóa '{modelName}' khỏi file cache model.");
                }
            }
            catch (Exception ex)
            {
                Log($"[CẢNH BÁO]: Không cập nhật được cache khi loại model: {ex.Message}");
            }
        }

        private void SelectDefaultModel()
        {
            if (cboModels.Items.Count == 0) return;

            int defaultIndex = -1;
            for (int i = 0; i < cboModels.Items.Count; i++)
            {
                string name = cboModels.Items[i]?.ToString() ?? "";
                if (name.Contains("2.5-flash-lite", StringComparison.OrdinalIgnoreCase))
                {
                    defaultIndex = i;
                    break;
                }
            }
            if (defaultIndex < 0)
            {
                for (int i = 0; i < cboModels.Items.Count; i++)
                {
                    string name = cboModels.Items[i]?.ToString() ?? "";
                    if (name.Contains("2.5-flash", StringComparison.OrdinalIgnoreCase))
                    {
                        defaultIndex = i;
                        break;
                    }
                }
            }
            if (defaultIndex < 0) defaultIndex = 0;
            cboModels.SelectedIndex = defaultIndex;
        }

        private async Task FetchModelsAsync()
        {
            if (string.IsNullOrEmpty(loadedApiKey))
            {
                Log("[LỖI]: Không có API Key trong .env để lấy danh sách Model.");
                return;
            }

            try
            {
                Log("Đang kết nối Google API để lấy danh sách Models...");
                btnRefreshModels.Enabled = false;
                cboModels.Items.Clear();
                exhaustedModels.Clear();

                string url = $"https://generativelanguage.googleapis.com/v1beta/models?key={Uri.EscapeDataString(loadedApiKey)}";
                var response = await HttpClient.GetAsync(url);
                string json = await response.Content.ReadAsStringAsync();

                if (!response.IsSuccessStatusCode)
                {
                    Log($"[LỖI TẢI MODEL ({response.StatusCode})]: {json}");
                    AddFallbackModels();
                    return;
                }

                using var doc = JsonDocument.Parse(json);
                var rawModels = new List<string>();

                if (doc.RootElement.TryGetProperty("models", out JsonElement modelsElement))
                {
                    foreach (var model in modelsElement.EnumerateArray())
                    {
                        string name = model.GetProperty("name").GetString() ?? "";
                        string cleanName = name.Replace("models/", "").Trim();

                        bool supportsGenerateContent = false;
                        if (model.TryGetProperty("supportedGenerationMethods", out JsonElement methods))
                        {
                            foreach (var method in methods.EnumerateArray())
                            {
                                if (method.GetString() == "generateContent")
                                {
                                    supportsGenerateContent = true;
                                    break;
                                }
                            }
                        }

                        if (!supportsGenerateContent) continue;

                        if (cleanName.Contains("tts") ||
                            cleanName.Contains("image") ||
                            cleanName.Contains("embedding") ||
                            cleanName.Contains("computer-use") ||
                            cleanName.Contains("deep-research") ||
                            cleanName.EndsWith("-latest"))
                        {
                            continue;
                        }

                        rawModels.Add(cleanName);
                    }
                }

                Log($"-> Tìm thấy {rawModels.Count} candidates. Đang kiểm tra Quota thực tế từng Model...");

                var validModels = new List<string>();
                foreach (var modelName in rawModels)
                {
                    bool isAvailable = await TestModelQuotaAsync(modelName, loadedApiKey);
                    if (isAvailable)
                    {
                        validModels.Add(modelName);
                        cboModels.Items.Add(modelName);
                    }
                }

                if (validModels.Count > 0)
                {
                    SelectDefaultModel();
                    Log($"-> ĐÃ LỌC THÀNH CÔNG: Tìm thấy {validModels.Count} Model HOẠT ĐỘNG KHẢ DỤNG!");
                    SaveModelsToCache(validModels);
                }
                else
                {
                    Log("[CẢNH BÁO]: Không có model nào vượt qua kiểm tra Quota!");
                    AddFallbackModels();
                }
            }
            catch (Exception ex)
            {
                Log($"[LỖI LẤY MODEL]: {ex.Message}");
                AddFallbackModels();
            }
            finally
            {
                btnRefreshModels.Enabled = true;
            }
        }

        private async Task<bool> TestModelQuotaAsync(string modelName, string apiKey)
        {
            try
            {
                string encodedKey = Uri.EscapeDataString(apiKey.Trim());
                string url = $"https://generativelanguage.googleapis.com/v1beta/models/{modelName}:generateContent?key={encodedKey}";

                var testBody = new
                {
                    contents = new[]
                    {
                        new { parts = new[] { new { text = "Hi" } } }
                    }
                };

                string jsonPayload = JsonSerializer.Serialize(testBody);
                var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");

                var response = await HttpClient.PostAsync(url, content);

                if (response.IsSuccessStatusCode)
                {
                    Log($"   [✓] {modelName}: Sẵn sàng (Quota OK)");
                    return true;
                }

                Log($"   [X] {modelName}: Bỏ qua (Lỗi {(int)response.StatusCode} - {response.StatusCode})");
                return false;
            }
            catch
            {
                return false;
            }
        }

        private void AddFallbackModels()
        {
            cboModels.Items.Clear();
            cboModels.Items.Add("gemini-2.5-flash-lite");
            cboModels.Items.Add("gemini-2.5-flash");
            cboModels.SelectedIndex = 0;
        }

        private void BtnBrowse_Click(object sender, EventArgs e)
        {
            using var ofd = new OpenFileDialog();
            ofd.Filter = "Media Files|*.mp4;*.mp3;*.wav;*.m4a;*.mkv;*.avi|All Files|*.*";
            if (ofd.ShowDialog() == DialogResult.OK)
            {
                txtInputPath.Text = ofd.FileName;
            }
        }

        private async void BtnStart_Click(object sender, EventArgs e)
        {
            if (string.IsNullOrEmpty(loadedApiKey))
            {
                MessageBox.Show("Không tìm thấy API_KEY trong file .env!", "Lỗi API Key", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            if (string.IsNullOrWhiteSpace(txtInputPath.Text))
            {
                MessageBox.Show("Vui lòng chọn file local hoặc nhập đường dẫn URL YouTube!", "Cảnh báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // Reset trạng thái pause cũ
            ResetPauseState();

            btnStart.Enabled = false;
            btnContinue.Enabled = false;
            txtLog.Clear();
            SetProgress(0, "Bắt đầu tiến trình");
            Log($"[{DateTime.Now:HH:mm:ss}] === BẮT ĐẦU TIẾN TRÌNH TẠO PHỤ ĐỀ ===");

            await ProcessPipelineAsync(loadedApiKey);

            if (!isPausedForQuota)
            {
                btnStart.Enabled = true;
            }
        }

        private async void BtnContinue_Click(object sender, EventArgs e)
        {
            if (!isPausedForQuota || pendingSubtitles == null || string.IsNullOrEmpty(pendingTranslateFile))
            {
                MessageBox.Show("Không có tiến trình nào đang tạm dừng.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string selectedModel = cboModels.SelectedItem?.ToString() ?? "";
            if (string.IsNullOrEmpty(selectedModel))
            {
                MessageBox.Show("Vui lòng chọn một model khác trước khi tiếp tục!", "Cảnh báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (exhaustedModels.Contains(selectedModel))
            {
                MessageBox.Show($"Model '{selectedModel}' đã hết quota. Vui lòng chọn model khác!", "Model đã hết", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            btnContinue.Enabled = false;
            btnStart.Enabled = false;
            isPausedForQuota = false;

            Log($"\n[{DateTime.Now:HH:mm:ss}] === TIẾP TỤC DỊCH VỚI MODEL [{selectedModel}] ===");

            await ResumeTranslationAsync(selectedModel);

            if (!isPausedForQuota)
            {
                btnStart.Enabled = true;
                btnContinue.Enabled = false;
            }
        }

        private void ResetPauseState()
        {
            isPausedForQuota = false;
            pendingSubtitles = null;
            pendingTranslateFile = null;
            pendingTargetLang = null;
            pendingContext = null;
            pendingCustomPrompt = null;
            pendingApiKey = null;
            btnContinue.Enabled = false;
        }

        private async Task ProcessPipelineAsync(string apiKey)
        {
            string audioFilePath = "";
            string convertedAudioPath = "";
            bool isYoutube = rdoYoutube.Checked;
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string ffmpegPath = Path.Combine(baseDir, "ffmpeg.exe");

            try
            {
                if (isYoutube)
                {
                    SetIndeterminate("Đang tải audio từ YouTube...");
                    Log("Đang tải âm thanh từ YouTube...");
                    audioFilePath = await DownloadYoutubeAudioAsync(txtInputPath.Text.Trim());
                }
                else
                {
                    audioFilePath = txtInputPath.Text.Trim();
                }

                if (string.IsNullOrEmpty(audioFilePath) || !File.Exists(audioFilePath))
                {
                    Log("[LỖI] File âm thanh không tồn tại!");
                    SetProgress(0, "Lỗi - không tìm thấy file âm thanh");
                    return;
                }

                SetProgress(20, "Đã có file âm thanh");

                // Whisper.net chỉ hỗ trợ đúng 16kHz mono PCM → luôn chuẩn hoá bằng ffmpeg
                // (kể cả audio từ YouTube vì yt-dlp xuất WAV thường là 44.1/48kHz)
                EnsureFFmpegExists(ffmpegPath);

                string inputDir = Path.Combine(baseDir, "input");
                Directory.CreateDirectory(inputDir);
                convertedAudioPath = Path.Combine(inputDir, $"convert_{DateTime.Now:yyyyMMdd_HHmmss}.wav");

                SetIndeterminate("Đang chuẩn hoá audio (16kHZ)...");
                Log("Đang chuẩn hoá audio...");
                await ConvertToWavAsync(audioFilePath, ffmpegPath, convertedAudioPath);

                // Xóa file gốc tạm của YouTube (nếu có) trước khi gán path mới
                if (isYoutube && !string.IsNullOrEmpty(audioFilePath) && File.Exists(audioFilePath)
                    && !string.Equals(audioFilePath, convertedAudioPath, StringComparison.OrdinalIgnoreCase))
                {
                    try { File.Delete(audioFilePath); } catch { /* ignore */ }
                }

                audioFilePath = convertedAudioPath;
                Log("-> Chuẩn hoá audio thành công (16kHz mono)!");
                SetProgress(30, "Đã chuẩn hoá audio");

                string selectedWhisperModel = cboWhisperModels.SelectedItem?.ToString() ?? "base";
                string modelFileName = $"ggml-{selectedWhisperModel}.bin";
                string modelPath = Path.Combine(baseDir, "models", modelFileName);

                if (!File.Exists(modelPath))
                {
                    SetIndeterminate($"Đang tải Whisper model [{selectedWhisperModel}]...");
                }
                await EnsureWhisperModelExistsAsync(selectedWhisperModel, modelPath);
                SetProgress(40, "Đã sẵn sàng Whisper model");

                SetIndeterminate("Đang nhận dạng giọng nói (Whisper)...");
                Log("Đang chạy Whisper.net để nhận dạng giọng nói...");
                var rawSubtitles = await TranscribeAudioAsync(audioFilePath, modelPath, txtSourceLang.Text.Trim());
                Log($"-> Băng ghi âm hoàn tất: {rawSubtitles.Count} câu thoại.");
                SetProgress(60, "Nhận dạng giọng nói hoàn tất");

                if (rawSubtitles.Count == 0)
                {
                    Log("[CẢNH BÁO]: Không nhận dạng được thoại nào từ audio!");
                    SetProgress(0, "Không nhận dạng được thoại nào");
                    return;
                }

                // TẠO CÁC PATH XUẤT FILE
                string outputDir = Path.Combine(baseDir, "output");
                Directory.CreateDirectory(outputDir);

                string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                string targetLang = txtTargetLang.Text.Trim();
                string cleanLangCode = string.IsNullOrWhiteSpace(targetLang) ? "translated" : targetLang.ToLower();

                string orgOutputFile = Path.Combine(outputDir, $"subtitle_{timestamp}_org.srt");
                string translateOutputFile = Path.Combine(outputDir, $"subtitle_{timestamp}_{cleanLangCode}.srt");

                // 1. Lưu toàn bộ File Phụ Đề Gốc (có xuống dòng YouTube)
                string rawSrtString = SrtHelper.BuildSrtString(rawSubtitles, wrapForYoutube: true);
                await File.WriteAllTextAsync(orgOutputFile, rawSrtString, Encoding.UTF8);
                Log($"-> Đã lưu File gốc tại: {orgOutputFile}");
                SetProgress(65, "Đã lưu file phụ đề gốc");

                // 2. Bắt đầu dịch (có hỗ trợ pause/resume)
                string selectedModel = cboModels.SelectedItem?.ToString() ?? "gemini-2.5-flash";
                Log($"[BẮT ĐẦU DỊCH] Đang gửi dữ liệu sang AI [{selectedModel}]...");

                if (File.Exists(translateOutputFile)) File.Delete(translateOutputFile);

                // Lưu trạng thái để có thể resume
                pendingSubtitles = rawSubtitles;
                pendingTranslateFile = translateOutputFile;
                pendingTargetLang = targetLang;
                pendingContext = txtVideoContext.Text.Trim();
                pendingCustomPrompt = txtCustomPrompt.Text.Trim();
                pendingApiKey = apiKey;

                await TranslateAllChunksAsync(rawSubtitles, translateOutputFile, targetLang,
                    txtVideoContext.Text.Trim(), txtCustomPrompt.Text.Trim(), apiKey, selectedModel);

                if (!isPausedForQuota)
                {
                    Log("\n=== HOÀN THÀNH TIẾN TRÌNH ===");
                    Log($"-> File dịch đã lưu hoàn chỉnh tại: {translateOutputFile}");
                    SetProgress(100, "Hoàn thành!");
                    ResetPauseState();
                }
            }
            catch (Exception ex)
            {
                Log($"[LỖI TIẾN TRÌNH]: {ex.Message}");
                SetProgress(0, "Lỗi - tiến trình đã dừng");
                ResetPauseState();
            }
            finally
            {
                // Luôn dọn file WAV đã chuẩn hoá (16kHz)
                if (!string.IsNullOrEmpty(convertedAudioPath) && File.Exists(convertedAudioPath))
                {
                    try
                    {
                        File.Delete(convertedAudioPath);
                        Log("-> Đã dọn dẹp file WAV đã chuẩn hoá.");
                    }
                    catch (Exception ex)
                    {
                        Log($"[CẢNH BÁO]: Không thể xóa file WAV tạm: {ex.Message}");
                    }
                }
            }
        }

        /// <summary>
        /// Tiếp tục dịch từ mốc thời gian cuối cùng đã có trong file SRT hiện tại.
        /// </summary>
        private async Task ResumeTranslationAsync(string newModel)
        {
            if (pendingSubtitles == null || string.IsNullOrEmpty(pendingTranslateFile))
                return;

            try
            {
                // Đọc file hiện tại để tìm EndTime cuối cùng đã dịch
                TimeSpan lastEndTime = TimeSpan.Zero;
                if (File.Exists(pendingTranslateFile))
                {
                    lastEndTime = GetLastEndTimeFromSrtFile(pendingTranslateFile);
                    Log($"-> Mốc thời gian cuối cùng đã có trong file: {SrtHelper.FormatTimestamp(lastEndTime)}");
                }

                // Lọc các câu còn lại (StartTime > lastEndTime)
                var remaining = pendingSubtitles
                    .Where(s => s.StartTime > lastEndTime)
                    .ToList();

                if (remaining.Count == 0)
                {
                    Log("-> Không còn câu nào cần dịch. File đã hoàn chỉnh!");
                    SetProgress(100, "Hoàn thành!");
                    ResetPauseState();
                    return;
                }

                Log($"-> Còn lại {remaining.Count}/{pendingSubtitles.Count} câu cần dịch tiếp...");

                await TranslateAllChunksAsync(
                    remaining,
                    pendingTranslateFile!,
                    pendingTargetLang ?? "vi",
                    pendingContext ?? "",
                    pendingCustomPrompt ?? "",
                    pendingApiKey ?? loadedApiKey,
                    newModel,
                    isResume: true
                );

                if (!isPausedForQuota)
                {
                    Log("\n=== HOÀN THÀNH TIẾN TRÌNH (sau khi tiếp tục) ===");
                    Log($"-> File dịch đã lưu hoàn chỉnh tại: {pendingTranslateFile}");
                    SetProgress(100, "Hoàn thành!");
                    ResetPauseState();
                }
            }
            catch (Exception ex)
            {
                Log($"[LỖI TIẾP TỤC]: {ex.Message}");
                SetProgress(0, "Lỗi khi tiếp tục");
            }
        }

        /// <summary>
        /// Dịch danh sách câu theo chunk. Nếu gặp Quota → tạm dừng và bật nút Tiếp tục.
        /// </summary>
        private async Task TranslateAllChunksAsync(
            List<SrtItem> itemsToTranslate,
            string translateOutputFile,
            string targetLang,
            string context,
            string customPrompt,
            string apiKey,
            string modelName,
            bool isResume = false)
        {
            int chunkSize = 40;
            var chunks = ChunkList(itemsToTranslate, chunkSize);
            int totalChunks = chunks.Count;

            for (int i = 0; i < totalChunks; i++)
            {
                if (isPausedForQuota) break;

                Log($"-> Đang dịch [{i + 1}/{totalChunks}] (khoảng {chunks[i].Count} câu)...");

                int basePercent = isResume ? 70 : 65;
                int chunkPercent = basePercent + (int)((i + 1) / (double)totalChunks * (98 - basePercent));
                SetProgress(chunkPercent, $"Đang dịch {i + 1}/{totalChunks}");

                var (success, translatedChunkSrt, isQuotaError) = await TranslateChunkWithRetryAsync(
                    chunks[i],
                    targetLang,
                    context,
                    customPrompt,
                    apiKey,
                    modelName
                );

                if (isQuotaError)
                {
                    // === XỬ LÝ HẾT QUOTA ===
                    Log($"\n[!] PHÁT HIỆN HẾT QUOTA / RATE LIMIT trên model [{modelName}]!");
                    Log("-> Tiến trình tạm dừng. Vui lòng chọn model khác rồi bấm 'TIẾP TỤC DỊCH'.");

                    // Loại model đã hết khỏi ComboBox
                    RemoveExhaustedModel(modelName);

                    isPausedForQuota = true;
                    btnContinue.Enabled = true;
                    btnStart.Enabled = false;

                    SetProgress(chunkPercent, "Tạm dừng - hết Quota. Chọn model khác & bấm Tiếp tục");
                    MessageBox.Show(
                        $"Model [{modelName}] đã hết Quota hoặc bị Rate Limit.\n\n" +
                        "Model này đã được loại khỏi danh sách.\n" +
                        "Hãy chọn model khác rồi bấm nút \"▶ TIẾP TỤC DỊCH\".",
                        "Hết Quota - Tạm dừng",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                    return;
                }

                // Ghi append kết quả — áp dụng xuống dòng YouTube cho text
                string wrappedChunk = WrapSrtContentText(translatedChunkSrt);
                await File.AppendAllTextAsync(translateOutputFile, wrappedChunk.TrimEnd() + "\n\n", Encoding.UTF8);

                await Task.Delay(500);
            }
        }

        /// <summary>
        /// Áp dụng WrapTextForYoutube lên phần text của mỗi block SRT (giữ nguyên index + timestamp).
        /// </summary>
        private static string WrapSrtContentText(string srtContent)
        {
            if (string.IsNullOrWhiteSpace(srtContent))
                return srtContent ?? "";

            try
            {
                var parsed = SrtHelper.ParseSrtContent(srtContent);
                if (parsed.IsValidFormat && parsed.Items.Count > 0)
                    return SrtHelper.BuildSrtString(parsed.Items, wrapForYoutube: true);
                return srtContent;
            }
            catch
            {
                return srtContent;
            }
        }

        /// <summary>
        /// Loại model đã hết quota khỏi ComboBox, đánh dấu và xóa khỏi file cache.
        /// </summary>
        private void RemoveExhaustedModel(string modelName)
        {
            exhaustedModels.Add(modelName);

            if (InvokeRequired)
            {
                Invoke(new Action(() => RemoveExhaustedModel(modelName)));
                return;
            }

            int idx = cboModels.Items.IndexOf(modelName);
            if (idx >= 0)
            {
                cboModels.Items.RemoveAt(idx);
                Log($"-> Đã loại model '{modelName}' khỏi danh sách chọn.");
            }

            // Đồng bộ xóa khỏi file cache để lần mở sau không còn model hết quota
            RemoveModelFromCache(modelName);

            // Tự chọn model còn lại nếu có
            if (cboModels.Items.Count > 0)
            {
                cboModels.SelectedIndex = 0;
            }
            else
            {
                Log("[CẢNH BÁO]: Không còn model nào khả dụng trong danh sách!");
                AddFallbackModels();
            }
        }

        /// <summary>
        /// Đọc file SRT hiện có và trả về EndTime lớn nhất (mốc cuối cùng đã ghi).
        /// </summary>
        private TimeSpan GetLastEndTimeFromSrtFile(string srtPath)
        {
            try
            {
                string content = File.ReadAllText(srtPath, Encoding.UTF8);
                // Timestamp dạng: 00:01:23,456 --> 00:01:25,789
                var matches = Regex.Matches(content,
                    @"(\d{2}):(\d{2}):(\d{2})[,.](\d{3})\s*-->\s*(\d{2}):(\d{2}):(\d{2})[,.](\d{3})");

                TimeSpan maxEnd = TimeSpan.Zero;
                foreach (Match m in matches)
                {
                    int h = int.Parse(m.Groups[5].Value);
                    int min = int.Parse(m.Groups[6].Value);
                    int sec = int.Parse(m.Groups[7].Value);
                    int ms = int.Parse(m.Groups[8].Value);
                    var end = new TimeSpan(0, h, min, sec, ms);
                    if (end > maxEnd) maxEnd = end;
                }
                return maxEnd;
            }
            catch
            {
                return TimeSpan.Zero;
            }
        }

        private List<List<T>> ChunkList<T>(List<T> source, int chunkSize)
        {
            var result = new List<List<T>>();
            for (int i = 0; i < source.Count; i += chunkSize)
            {
                result.Add(source.GetRange(i, Math.Min(chunkSize, source.Count - i)));
            }
            return result;
        }

        /// <summary>
        /// Dịch 1 chunk. Trả về (success, text, isQuotaError).
        /// </summary>
        private async Task<(bool success, string text, bool isQuotaError)> TranslateChunkWithRetryAsync(
            List<SrtItem> chunkItems,
            string targetLang,
            string context,
            string customPrompt,
            string apiKey,
            string modelName,
            int maxRetries = 3)
        {
            // Gửi API không wrap để prompt gọn; file ghi ra sẽ wrap sau
            string rawChunkSrt = SrtHelper.BuildSrtString(chunkItems, wrapForYoutube: false);

            for (int attempt = 1; attempt <= maxRetries; attempt++)
            {
                try
                {
                    string cleanModel = modelName.Replace("models/", "").Trim();
                    string encodedKey = Uri.EscapeDataString(apiKey.Trim());
                    string urlString = $"https://generativelanguage.googleapis.com/v1beta/models/{cleanModel}:generateContent?key={encodedKey}";

                    string fullSystemPrompt = $"""
                    {customPrompt}

                    [NGỮ CẢNH / CHUYÊN NGÀNH CỦA VIDEO]:
                    {context}

                    [YÊU CẦU BẮT BUỘC]:
                    1. Dịch toàn bộ nội dung phụ đề sang ngôn ngữ mã '{targetLang}'.
                    2. Giữ nguyên 100% cấu trúc file SRT (Số thứ tự, Timestamp '00:00:00,000 --> 00:00:00,000').
                    3. Không bỏ sót bất kỳ đoạn thoại nào.
                    4. Trả về định dạng SRT thô, KHÔNG bọc trong khối markdown ```srt hay ghi thêm giải thích.

                    [NỘI DUNG SRT GỐC]:
                    {rawChunkSrt}
                    """;

                    var requestBody = new
                    {
                        contents = new[] { new { parts = new[] { new { text = fullSystemPrompt } } } }
                    };

                    string jsonPayload = JsonSerializer.Serialize(requestBody);
                    var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");

                    var response = await HttpClient.PostAsync(urlString, content);
                    string jsonResponse = await response.Content.ReadAsStringAsync();

                    // Phát hiện Quota / Rate Limit
                    if (IsQuotaOrRateLimitError(response, jsonResponse))
                    {
                        Log($"   [QUOTA/RATE LIMIT] Model hết quota hoặc bị giới hạn (HTTP {(int)response.StatusCode}).");
                        return (false, rawChunkSrt, true);
                    }

                    if (response.IsSuccessStatusCode)
                    {
                        using var doc = JsonDocument.Parse(jsonResponse);
                        var candidates = doc.RootElement.GetProperty("candidates");
                        if (candidates.GetArrayLength() > 0)
                        {
                            string translatedText = candidates[0]
                                .GetProperty("content")
                                .GetProperty("parts")[0]
                                .GetProperty("text")
                                .GetString() ?? rawChunkSrt;

                            translatedText = CleanSrtResponse(translatedText);
                            return (true, translatedText, false);
                        }
                    }

                    Log($"   [Thử lại {attempt}/{maxRetries}] Lỗi API: {response.StatusCode}. Chờ 2s...");
                }
                catch (TaskCanceledException ex) when (ex.InnerException is TimeoutException || !ex.CancellationToken.IsCancellationRequested)
                {
                    Log($"   [Thử lại {attempt}/{maxRetries}] Timeout (request quá 5 phút): {ex.Message}");
                }
                catch (Exception ex)
                {
                    // Kiểm tra message có chứa dấu hiệu quota không
                    if (IsQuotaMessage(ex.Message))
                    {
                        Log($"   [QUOTA] Exception: {ex.Message}");
                        return (false, rawChunkSrt, true);
                    }
                    Log($"   [Thử lại {attempt}/{maxRetries}] Exception: {ex.Message}");
                }

                await Task.Delay(2000);
            }

            Log($"   [CẢNH BÁO]: Lỗi dịch Chunk sau {maxRetries} lần thử. Giữ nguyên gốc cho chunk này!");
            return (false, rawChunkSrt, false);
        }

        private static bool IsQuotaOrRateLimitError(HttpResponseMessage response, string body)
        {
            int code = (int)response.StatusCode;
            if (code == 429 || code == 403)
                return true;

            string lower = (body ?? "").ToLowerInvariant();
            return lower.Contains("resource_exhausted")
                || lower.Contains("quota")
                || lower.Contains("rate limit")
                || lower.Contains("rate_limit")
                || lower.Contains("exceeded your current quota")
                || lower.Contains("tokens per minute");
        }

        private static bool IsQuotaMessage(string message)
        {
            if (string.IsNullOrEmpty(message)) return false;
            string lower = message.ToLowerInvariant();
            return lower.Contains("resource_exhausted")
                || lower.Contains("quota")
                || lower.Contains("rate limit")
                || lower.Contains("429");
        }

        /// <summary>
        /// Làm sạch response từ Gemini: bỏ markdown, bỏ giải thích thừa.
        /// </summary>
        private static string CleanSrtResponse(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return text;

            text = text.Replace("```srt", "").Replace("```SRT", "").Replace("```", "").Trim();

            // Nếu model vẫn thêm dòng giải thích trước số 1, cắt từ dòng số đầu tiên
            var lines = text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            int startIdx = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                if (Regex.IsMatch(lines[i].Trim(), @"^\d+$"))
                {
                    startIdx = i;
                    break;
                }
            }

            if (startIdx > 0)
            {
                text = string.Join(Environment.NewLine, lines.Skip(startIdx));
            }

            return text.Trim();
        }

        [Obsolete("Hàm lỗi thời")]
        private async Task<string> TranslateSubtitlesWithGeminiAsync(List<SrtItem> items, string targetLang, string context, string customPrompt, string apiKey, string modelName)
        {
            string rawSrt = SrtHelper.BuildSrtString(items, wrapForYoutube: false);

            if (string.IsNullOrWhiteSpace(rawSrt))
            {
                Log("[CẢNH BÁO]: Nội dung phụ đề gốc rỗng, không có gì để dịch!");
                return rawSrt;
            }

            string cleanModel = (modelName ?? "gemini-2.0-flash").Trim();
            if (cleanModel.StartsWith("models/"))
            {
                cleanModel = cleanModel.Replace("models/", "");
            }

            string cleanKey = (apiKey ?? "").Trim();
            if (string.IsNullOrEmpty(cleanKey))
            {
                Log("[LỖI API]: API_KEY bị rỗng hoặc chưa được tải từ file .env!");
                return rawSrt;
            }

            string encodedKey = Uri.EscapeDataString(cleanKey);
            string urlString = $"https://generativelanguage.googleapis.com/v1beta/models/{cleanModel}:generateContent?key={encodedKey}";

            if (!Uri.TryCreate(urlString, UriKind.Absolute, out Uri requestUri))
            {
                Log($"[LỖI API]: Chuỗi URL không hợp lệ!");
                return rawSrt;
            }

            string fullSystemPrompt = $"""
        {customPrompt}

        [NGỮ CẢNH / CHUYÊN NGÀNH CỦA VIDEO]:
        {context}

        [YÊU CẦU BẮT BUỘC]:
        1. Dịch toàn bộ nội dung phụ đề sang ngôn ngữ mã '{targetLang}'.
        2. Giữ nguyên 100% cấu trúc file SRT (Số thứ tự, Timestamp '00:00:00,000 --> 00:00:00,000').
        3. Dựa vào ngữ cảnh được cung cấp ở trên để chọn từ ngữ phù hợp nhất với chủ đề video (Văn hóa, Y học, Game, IT, v.v.).
        4. Trả về định dạng SRT thô, KHÔNG bọc trong khối markdown ```srt hay ghi thêm giải thích.

        [NỘI DUNG SRT GỐC]:
        {rawSrt}
        """;

            var requestBody = new
            {
                contents = new[]
                {
                    new { parts = new[] { new { text = fullSystemPrompt } } }
                }
            };

            string jsonPayload = JsonSerializer.Serialize(requestBody);

            Log($"-> Gửi request tới model: {cleanModel}");

            var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");
            var response = await HttpClient.PostAsync(requestUri, content);
            string jsonResponse = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                Log($"[LỖI API ({response.StatusCode})]: {jsonResponse}");
                return rawSrt;
            }

            try
            {
                using var doc = JsonDocument.Parse(jsonResponse);
                var candidates = doc.RootElement.GetProperty("candidates");
                if (candidates.GetArrayLength() == 0)
                {
                    Log("[LỖI GEMINI]: API không trả về kết quả nào.");
                    return rawSrt;
                }

                string translatedText = candidates[0]
                    .GetProperty("content")
                    .GetProperty("parts")[0]
                    .GetProperty("text")
                    .GetString() ?? rawSrt;

                translatedText = CleanSrtResponse(translatedText);
                Log("-> Dịch phụ đề bằng Gemini thành công!");
                return translatedText;
            }
            catch (Exception ex)
            {
                Log($"[LỖI PARSE JSON]: {ex.Message}");
                return rawSrt;
            }
        }

        private async Task EnsureYtDlpExistsAsync(string ytDlpPath)
        {
            if (File.Exists(ytDlpPath)) return;
            Log("Đang tải công cụ yt-dlp...");
            const string url = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe";

            try
            {
                using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
                client.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64)");

                var data = await client.GetByteArrayAsync(url);
                await File.WriteAllBytesAsync(ytDlpPath, data);
                Log("-> Tải yt-dlp thành công!");
            }
            catch (HttpRequestException ex)
            {
                throw new Exception($"Không thể tải yt-dlp.exe (lỗi mạng/HTTP: {ex.Message}). Kiểm tra kết nối Internet hoặc tường lửa/proxy.", ex);
            }
            catch (TaskCanceledException ex)
            {
                throw new Exception("Tải yt-dlp.exe quá thời gian chờ (timeout). Kiểm tra tốc độ mạng và thử lại.", ex);
            }
            catch (IOException ex)
            {
                throw new Exception($"Không thể ghi file yt-dlp.exe vào ổ đĩa: {ex.Message}. Kiểm tra quyền ghi thư mục hoặc phần mềm diệt virus có đang chặn không.", ex);
            }
        }

        private void EnsureFFmpegExists(string ffmpegPath)
        {
            if (File.Exists(ffmpegPath)) return;

            throw new Exception(
                $"Không tìm thấy ffmpeg.exe tại: {ffmpegPath}\n" +
                "Vui lòng tải ffmpeg.exe (bản Windows, static build) và đặt vào đúng thư mục trên " +
                "(cùng thư mục với file .exe của chương trình, nơi yt-dlp.exe đang được tải về).");
        }

        private async Task ConvertToWavAsync(string inputPath, string ffmpegPath, string outputWavPath)
        {
            var psi = new ProcessStartInfo
            {
                FileName = ffmpegPath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            psi.ArgumentList.Add("-y");
            psi.ArgumentList.Add("-hide_banner");
            psi.ArgumentList.Add("-loglevel");
            psi.ArgumentList.Add("error");
            psi.ArgumentList.Add("-i");
            psi.ArgumentList.Add(inputPath);
            psi.ArgumentList.Add("-vn");
            psi.ArgumentList.Add("-ar");
            psi.ArgumentList.Add("16000");
            psi.ArgumentList.Add("-ac");
            psi.ArgumentList.Add("1");
            psi.ArgumentList.Add("-c:a");
            psi.ArgumentList.Add("pcm_s16le");
            psi.ArgumentList.Add(outputWavPath);

            using var process = new Process { StartInfo = psi };
            process.Start();

            var stdErrTask = process.StandardError.ReadToEndAsync();
            var stdOutTask = process.StandardOutput.ReadToEndAsync();

            await process.WaitForExitAsync();
            string stdErr = await stdErrTask;
            await stdOutTask;

            if (!File.Exists(outputWavPath))
            {
                throw new Exception($"Chuyển đổi audio bằng ffmpeg thất bại: {stdErr}");
            }
        }

        private async Task<string> DownloadYoutubeAudioAsync(string url)
        {
            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string inputDir = Path.Combine(baseDir, "input");
                Directory.CreateDirectory(inputDir);

                string ytDlpPath = Path.Combine(baseDir, "yt-dlp.exe");
                string ffmpegPath = Path.Combine(baseDir, "ffmpeg.exe");

                await EnsureYtDlpExistsAsync(ytDlpPath);
                EnsureFFmpegExists(ffmpegPath);

                string outputTemplate = Path.Combine(inputDir, "yt_%(id)s.%(ext)s");

                var psi = new ProcessStartInfo
                {
                    FileName = ytDlpPath,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                psi.ArgumentList.Add("-f");
                psi.ArgumentList.Add("bestaudio");
                psi.ArgumentList.Add("-x");
                psi.ArgumentList.Add("--audio-format");
                psi.ArgumentList.Add("wav");
                psi.ArgumentList.Add("--audio-quality");
                psi.ArgumentList.Add("0");
                psi.ArgumentList.Add("-o");
                psi.ArgumentList.Add(outputTemplate);
                psi.ArgumentList.Add("--ffmpeg-location");
                psi.ArgumentList.Add(baseDir);
                psi.ArgumentList.Add(url);

                using var process = new Process { StartInfo = psi };
                process.Start();

                string stdOut = await process.StandardOutput.ReadToEndAsync();
                string stdErr = await process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync();

                // Tìm file wav vừa tạo
                var wavFiles = Directory.GetFiles(inputDir, "yt_*.wav")
                    .OrderByDescending(f => File.GetCreationTime(f))
                    .ToList();

                if (wavFiles.Count == 0)
                {
                    throw new Exception($"yt-dlp không tạo được file audio.\nStdout: {stdOut}\nStderr: {stdErr}");
                }

                return wavFiles[0];
            }
            catch (Exception ex)
            {
                throw new Exception($"Lỗi tải audio YouTube: {ex.Message}", ex);
            }
        }

        private async Task EnsureWhisperModelExistsAsync(string modelName, string modelPath)
        {
            if (File.Exists(modelPath))
            {
                Log($"-> Đã có model Whisper [{modelName}].");
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(modelPath)!);
            Log($"Chưa có model '{modelName}', đang tải tự động từ HuggingFace/Whisper.net...");

            GgmlType ggmlType = modelName.ToLower() switch
            {
                "tiny" => GgmlType.Tiny,
                "tiny.en" => GgmlType.TinyEn,
                "base" => GgmlType.Base,
                "base.en" => GgmlType.BaseEn,
                "small" => GgmlType.Small,
                "small.en" => GgmlType.SmallEn,
                "medium" => GgmlType.Medium,
                "medium.en" => GgmlType.MediumEn,
                "large-v3" => GgmlType.LargeV3,
                "large-v3-turbo" => GgmlType.LargeV3Turbo,
                _ => GgmlType.Base
            };

            using var modelStream = await WhisperGgmlDownloader.GetGgmlModelAsync(ggmlType);
            using var fileStream = File.Create(modelPath);
            await modelStream.CopyToAsync(fileStream);

            Log($"-> Tải thành công Whisper model [{modelName}]!");
        }

        private async Task<List<SrtItem>> TranscribeAudioAsync(string audioPath, string modelPath, string language)
        {
            var items = new List<SrtItem>();
            using var whisperFactory = WhisperFactory.FromPath(modelPath);
            using var processor = whisperFactory.CreateBuilder().WithLanguage(language).Build();

            using var fileStream = File.OpenRead(audioPath);
            int index = 1;

            await foreach (var result in processor.ProcessAsync(fileStream))
            {
                items.Add(new SrtItem
                {
                    Index = index++,
                    StartTime = result.Start,
                    EndTime = result.End,
                    Text = result.Text.Trim()
                });
            }

            return items;
        }

        private void SetProgress(int percent, string status)
        {
            if (progressBar.InvokeRequired)
            {
                progressBar.Invoke(new Action(() => SetProgress(percent, status)));
                return;
            }

            percent = Math.Clamp(percent, 0, 100);

            if (progressBar.Style != ProgressBarStyle.Continuous)
            {
                progressBar.Style = ProgressBarStyle.Continuous;
            }

            progressBar.Value = percent;
            lblProgressStatus.Text = $"{status} ({percent}%)";
        }

        private void SetIndeterminate(string status)
        {
            if (progressBar.InvokeRequired)
            {
                progressBar.Invoke(new Action(() => SetIndeterminate(status)));
                return;
            }

            progressBar.Style = ProgressBarStyle.Marquee;
            progressBar.MarqueeAnimationSpeed = 30;
            lblProgressStatus.Text = status;
        }

        private void Log(string message)
        {
            if (txtLog.InvokeRequired)
            {
                txtLog.Invoke(new Action(() => Log(message)));
                return;
            }

            txtLog.AppendText(message + Environment.NewLine);
            txtLog.SelectionStart = txtLog.TextLength;
            txtLog.ScrollToCaret();
        }
    }
}
