namespace SubtitleGeneratorWinForms
{
    /// <summary>
    /// Cửa sổ chính: 2 nút Translate | Merge trên cùng, chuyển form bằng cách che/hiện.
    /// Form kia vẫn tồn tại, chỉ bị form đang chọn che đi.
    /// </summary>
    public class ShellForm : Form
    {
        private readonly Panel navPanel;
        private readonly Panel contentPanel;
        private readonly Button btnTranslate;
        private readonly Button btnMerge;

        private readonly MainForm translateForm;
        private readonly MergeForm mergeForm;

        private Button activeNavButton;

        public ShellForm()
        {
            this.Text = "Bộ Tạo & Dịch Phụ Đề Tự Động";
            this.Size = new Size(900, 800);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.MinimumSize = new Size(700, 500);

            // --- Thanh nút trên cùng ---
            navPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 44,
                BackColor = Color.FromArgb(45, 45, 48),
                Padding = new Padding(8, 6, 8, 6)
            };

            btnTranslate = CreateNavButton("Translate", isFirst: true);
            btnMerge = CreateNavButton("Merge", isFirst: false);

            btnTranslate.Click += (s, e) => ShowTranslate();
            btnMerge.Click += (s, e) => ShowMerge();

            var flowNav = new FlowLayoutPanel
            {
                Dock = DockStyle.Left,
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = Color.Transparent
            };
            flowNav.Controls.Add(btnTranslate);
            flowNav.Controls.Add(btnMerge);
            navPanel.Controls.Add(flowNav);

            // --- Vùng nội dung ---
            contentPanel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = SystemColors.Control
            };

            // Nhúng 2 form (không phải cửa sổ riêng)
            translateForm = new MainForm();
            PrepareEmbedded(translateForm);

            mergeForm = new MergeForm();
            PrepareEmbedded(mergeForm);

            contentPanel.Controls.Add(mergeForm);      // dưới
            contentPanel.Controls.Add(translateForm);  // trên (mặc định hiện)

            // Quan trọng: thêm content TRƯỚC nav khi dùng Dock,
            // nhưng nav Dock=Top phải được Add sau content (hoặc Add nav trước rồi content)
            // để Fill không chiếm hết cả vùng Top.
            this.Controls.Add(contentPanel);
            this.Controls.Add(navPanel);

            // Mặc định tab Translate
            ShowTranslate();
        }

        private static Button CreateNavButton(string text, bool isFirst)
        {
            return new Button
            {
                Text = text,
                Width = 120,
                Height = 32,
                FlatStyle = FlatStyle.Flat,
                ForeColor = Color.White,
                BackColor = Color.FromArgb(63, 63, 70),
                Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Margin = new Padding(isFirst ? 0 : 6, 0, 0, 0)
            };
        }

        private static void PrepareEmbedded(Form form)
        {
            form.TopLevel = false;
            form.FormBorderStyle = FormBorderStyle.None;
            form.Dock = DockStyle.Fill;
            form.Visible = false;
            // Đảm bảo form con nhận đủ sự kiện layout khi hiện
            form.AutoScroll = true;
        }

        private void ShowTranslate()
        {
            mergeForm.Hide();
            translateForm.Show();
            translateForm.BringToFront();
            SetActiveNav(btnTranslate);
            this.Text = "Translate — Bộ Tạo & Dịch Phụ Đề Tự Động";
        }

        private void ShowMerge()
        {
            translateForm.Hide();
            mergeForm.Show();
            mergeForm.BringToFront();
            SetActiveNav(btnMerge);
            this.Text = "Merge — Gộp Phụ Đề Song Ngữ";
        }

        private void SetActiveNav(Button active)
        {
            foreach (var btn in new[] { btnTranslate, btnMerge })
            {
                if (btn == active)
                {
                    btn.BackColor = Color.FromArgb(0, 122, 204);
                    btn.FlatAppearance.BorderSize = 0;
                }
                else
                {
                    btn.BackColor = Color.FromArgb(63, 63, 70);
                }
            }
            activeNavButton = active;
        }
    }
}
