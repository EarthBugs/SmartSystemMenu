using System;
using System.Drawing;
using System.Windows.Forms;
using SmartSystemMenu.Native.Structs;
using SmartSystemMenu.Settings;

namespace SmartSystemMenu.Forms
{
    sealed class ContentAreaForm : Form
    {
        private readonly NumericUpDown _left = new NumericUpDown();
        private readonly NumericUpDown _top = new NumericUpDown();
        private readonly NumericUpDown _right = new NumericUpDown();
        private readonly NumericUpDown _bottom = new NumericUpDown();
        private readonly ComboBox _exitKey = new ComboBox();
        private readonly Label _size = new Label { AutoSize = true };
        private readonly Panel _preview = new Panel { Height = 112, Dock = DockStyle.Top };
        private readonly Button _save = new Button { AutoSize = true };
        private readonly Rect _frame;
        private readonly int _dpi;
        private readonly LanguageSettings _language;

        public ContentAreaProfile Profile { get; private set; }

        public ContentAreaForm(string executableName, Rect frame, int dpi, Rect offsets, FullscreenExitKey exitKey,
                               bool edgePreset, bool hasManualProfile, LanguageSettings language)
        {
            _frame = frame;
            _dpi = dpi;
            _language = language;
            Text = language.GetValue("size_content_calibrate", "Calibrate content area...");
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;

            var layout = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(14), ColumnCount = 2 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            Controls.Add(layout);

            AddFullWidth(layout, new Label
            {
                AutoSize = true,
                Text = executableName + " · " + frame.Width + " × " + frame.Height + " px · " +
                    Math.Round(100.0 * dpi / ContentAreaProfile.DefaultDpi) + "%",
                Margin = new Padding(3, 3, 3, 8)
            });
            AddFullWidth(layout, new Label
            {
                AutoSize = true,
                MaximumSize = new Size(405, 0),
                Text = language.GetValue("content_offsets_help", "Enter pixel offsets inward from the visible window edges."),
                Margin = new Padding(3, 0, 3, 8)
            });

            AddOffset(layout, _left, "lbl_size_form_left", "Left", offsets.Left);
            AddOffset(layout, _top, "lbl_size_form_top", "Top", offsets.Top);
            AddOffset(layout, _right, "content_offset_right", "Right", offsets.Right);
            AddOffset(layout, _bottom, "content_offset_bottom", "Bottom", offsets.Bottom);

            _exitKey.DropDownStyle = ComboBoxStyle.DropDownList;
            _exitKey.Items.AddRange(new object[] { "Esc", "F11", "Alt+Enter" });
            _exitKey.SelectedIndex = (int)exitKey;
            AddRow(layout, language.GetValue("content_exit_key", "Fullscreen exit key"), _exitKey);

            _preview.Paint += DrawPreview;
            AddFullWidth(layout, _preview);
            AddFullWidth(layout, _size);

            var buttons = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.RightToLeft,
                Dock = DockStyle.Top,
                Margin = new Padding(0, 10, 0, 0),
                WrapContents = false
            };
            _save.Text = language.GetValue("settings_btn_apply", "OK");
            _save.Click += (_, _) =>
            {
                Profile = new ContentAreaProfile(ReadOffsets(), _dpi, (FullscreenExitKey)_exitKey.SelectedIndex);
                DialogResult = DialogResult.OK;
            };
            var cancel = new Button { AutoSize = true, Text = language.GetValue("settings_btn_cancel", "Cancel"), DialogResult = DialogResult.Cancel };
            buttons.Controls.Add(_save);
            buttons.Controls.Add(cancel);
            if (hasManualProfile)
            {
                var reset = new Button
                {
                    AutoSize = true,
                    Text = edgePreset
                        ? language.GetValue("content_use_edge_preset", "Restore automatic measurement")
                        : language.GetValue("content_clear_profile", "Clear calibration"),
                    DialogResult = DialogResult.OK
                };
                buttons.Controls.Add(reset);
            }
            AddFullWidth(layout, buttons);
            AcceptButton = _save;
            CancelButton = cancel;
            UpdatePreview();
        }

        private void AddOffset(TableLayoutPanel layout, NumericUpDown input, string key, string fallback, int pixels)
        {
            input.Width = 106;
            input.Maximum = ContentAreaProfile.MaximumOffset;
            input.Value = Math.Max(0, Math.Min(ContentAreaProfile.MaximumOffset, pixels));
            input.ValueChanged += (_, _) => UpdatePreview();
            AddRow(layout, _language.GetValue(key, fallback), input);
        }

        private static void AddRow(TableLayoutPanel layout, string label, Control input)
        {
            int row = layout.RowCount++;
            layout.Controls.Add(new Label { AutoSize = true, Anchor = AnchorStyles.Left, Text = label }, 0, row);
            layout.Controls.Add(input, 1, row);
        }

        private static void AddFullWidth(TableLayoutPanel layout, Control control)
        {
            layout.Controls.Add(control, 0, layout.RowCount++);
            layout.SetColumnSpan(control, 2);
        }

        private Rect ReadOffsets() => new Rect
        {
            Left = (int)_left.Value,
            Top = (int)_top.Value,
            Right = (int)_right.Value,
            Bottom = (int)_bottom.Value
        };

        private void UpdatePreview()
        {
            var content = WindowContentArea.Inset(_frame, ReadOffsets());
            _save.Enabled = WindowContentArea.IsValid(content);
            _size.Text = _save.Enabled
                ? string.Format(_language.GetValue("content_area_dimensions", "Effective area {0} × {1} px"), content.Width, content.Height)
                : _language.GetValue("content_offsets_invalid", "The offsets must leave some area inside the window.");
            _preview.Invalidate();
        }

        private void DrawPreview(object sender, PaintEventArgs e)
        {
            const int padding = 8;
            float scale = Math.Min((_preview.ClientSize.Width - padding * 2f) / _frame.Width,
                                   (_preview.ClientSize.Height - padding * 2f) / _frame.Height);
            if (scale <= 0)
            {
                return;
            }
            var outline = new RectangleF((_preview.ClientSize.Width - _frame.Width * scale) / 2, padding,
                                          _frame.Width * scale, _frame.Height * scale);
            e.Graphics.FillRectangle(SystemBrushes.ControlLight, outline);
            var offsets = ReadOffsets();
            var content = WindowContentArea.Inset(_frame, offsets);
            if (WindowContentArea.IsValid(content))
            {
                e.Graphics.FillRectangle(SystemBrushes.Highlight, outline.Left + offsets.Left * scale, outline.Top + offsets.Top * scale,
                                         content.Width * scale, content.Height * scale);
            }
            e.Graphics.DrawRectangle(SystemPens.ControlDarkDark, outline.Left, outline.Top, outline.Width, outline.Height);
        }
    }
}
