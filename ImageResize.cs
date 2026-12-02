using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new ResizeWindow());
    }
}

internal enum ResizeMode { Fit, Stretch, Crop }
internal enum OutputFormat { Original, Png, Jpeg, Bmp }

internal static class ImageResize
{
    internal static Bitmap Load(string path)
    {
        using (var stream = File.OpenRead(path))
        using (var image = Image.FromStream(stream, true, true))
        {
            const int orientationId = 0x112;
            if (Array.IndexOf(image.PropertyIdList, orientationId) >= 0)
            {
                var value = image.GetPropertyItem(orientationId).Value;
                if (value.Length >= 2)
                {
                    var transforms = new[] {
                        RotateFlipType.RotateNoneFlipNone, RotateFlipType.RotateNoneFlipNone,
                        RotateFlipType.RotateNoneFlipX, RotateFlipType.Rotate180FlipNone,
                        RotateFlipType.Rotate180FlipX, RotateFlipType.Rotate90FlipX,
                        RotateFlipType.Rotate90FlipNone, RotateFlipType.Rotate270FlipX,
                        RotateFlipType.Rotate270FlipNone
                    };
                    int orientation = value[0] == 0 ? value[1] : value[0];
                    if (orientation >= 2 && orientation <= 8)
                        image.RotateFlip(transforms[orientation]);
                }
            }
            return new Bitmap(image);
        }
    }

    internal static Size Target(Size source, int width, int height, ResizeMode mode)
    {
        if (mode != ResizeMode.Fit)
            return new Size(width, height);

        double scale = Math.Min(width == 0 ? double.PositiveInfinity : (double)width / source.Width,
                                height == 0 ? double.PositiveInfinity : (double)height / source.Height);
        return new Size(Math.Max(1, (int)Math.Round(source.Width * scale)),
                        Math.Max(1, (int)Math.Round(source.Height * scale)));
    }

    internal static Bitmap Render(Bitmap source, Size target, ResizeMode mode, bool opaque)
    {
        if (target.Width > 20000 || target.Height > 20000 || (long)target.Width * target.Height > 64000000)
            throw new InvalidOperationException("输出尺寸超过限制（单边 20000 px、总计 6400 万像素）。");

        var result = new Bitmap(target.Width, target.Height, opaque ? PixelFormat.Format24bppRgb : PixelFormat.Format32bppArgb);
        try
        {
            using (var graphics = Graphics.FromImage(result))
            using (var attributes = new ImageAttributes())
            {
                graphics.Clear(opaque ? Color.White : Color.Transparent);
                graphics.CompositingMode = opaque ? CompositingMode.SourceOver : CompositingMode.SourceCopy;
                graphics.CompositingQuality = CompositingQuality.HighQuality;
                graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                attributes.SetWrapMode(WrapMode.TileFlipXY);

                var region = new RectangleF(0, 0, source.Width, source.Height);
                if (mode == ResizeMode.Crop)
                {
                    float scale = Math.Max((float)target.Width / source.Width, (float)target.Height / source.Height);
                    region.Width = target.Width / scale;
                    region.Height = target.Height / scale;
                    region.X = (source.Width - region.Width) / 2;
                    region.Y = (source.Height - region.Height) / 2;
                }
                graphics.DrawImage(source, new Rectangle(Point.Empty, target), region.X, region.Y,
                                   region.Width, region.Height, GraphicsUnit.Pixel, attributes);
            }
            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    internal static string Export(string path, string folder, int width, int height, ResizeMode mode, OutputFormat format)
    {
        if (format == OutputFormat.Original)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".jpg": case ".jpeg": format = OutputFormat.Jpeg; break;
                case ".bmp": format = OutputFormat.Bmp; break;
                default: format = OutputFormat.Png; break;
            }
        }
        string extension = format == OutputFormat.Jpeg ? ".jpg" : format == OutputFormat.Bmp ? ".bmp" : ".png";
        using (var source = Load(path))
        {
            Size size = Target(source.Size, width, height, mode);
            using (var result = Render(source, size, mode, format != OutputFormat.Png))
            {
                string stem = Path.GetFileNameWithoutExtension(path) + "_" + size.Width + "x" + size.Height;
                string output;
                int suffix = 1;
                do
                {
                    output = Path.Combine(folder, stem + (suffix == 1 ? "" : "_" + suffix) + extension);
                    suffix++;
                } while (File.Exists(output) || Directory.Exists(output));

                bool created = false;
                try
                {
                    using (var stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write))
                    {
                        created = true;
                        if (format == OutputFormat.Jpeg)
                        {
                            using (var parameters = new EncoderParameters(1))
                            {
                                var codec = Array.Find(ImageCodecInfo.GetImageEncoders(), item => item.FormatID == ImageFormat.Jpeg.Guid);
                                parameters.Param[0] = new EncoderParameter(Encoder.Quality, 92L);
                                result.Save(stream, codec, parameters);
                            }
                        }
                        else
                            result.Save(stream, format == OutputFormat.Bmp ? ImageFormat.Bmp : ImageFormat.Png);
                    }
                }
                catch
                {
                    if (created)
                    {
                        try { File.Delete(output); }
                        catch (IOException) { }
                        catch (UnauthorizedAccessException) { }
                    }
                    throw;
                }
                return output;
            }
        }
    }
}

internal sealed class ResizeWindow : Form
{
    private readonly ListBox files = new ListBox();
    private readonly PictureBox preview = new PictureBox();
    private readonly Label dimensions = new Label();
    private readonly Label hint = new Label();
    private readonly Label status = new Label();
    private readonly TextBox widthBox = new TextBox();
    private readonly TextBox heightBox = new TextBox();
    private readonly TextBox folderBox = new TextBox();
    private readonly ComboBox modeBox = new ComboBox();
    private readonly ComboBox formatBox = new ComboBox();
    private readonly TableLayoutPanel layout = new TableLayoutPanel();
    private TextBox lastEditedDimension;
    private bool fillingDimension;
    private bool working;

    internal ResizeWindow()
    {
        Text = "图片像素调整";
        Font = new Font("Microsoft YaHei UI", 10);
        BackColor = Color.FromArgb(246, 248, 251);
        AutoScaleMode = AutoScaleMode.Font;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(850, 575);
        MinimumSize = new Size(800, 555);

        layout.Dock = DockStyle.Fill;
        layout.Padding = new Padding(18);
        layout.ColumnCount = 1;
        layout.RowCount = 7;
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        for (int row = 3; row < 7; row++) layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(layout);

        var title = LabelFor("图片像素调整");
        title.Font = new Font(Font.FontFamily, 19, FontStyle.Bold);
        title.ForeColor = Color.FromArgb(25, 40, 63);
        layout.Controls.Add(title, 0, 0);

        layout.Controls.Add(Row(ActionButton("添加图片…", AddFiles),
                                ActionButton("移除选中", RemoveSelected),
                                LabelFor("支持拖入 JPG、PNG、BMP，可多选")), 0, 1);

        var middle = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        middle.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 43));
        middle.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 57));
        middle.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        files.Dock = DockStyle.Fill;
        files.IntegralHeight = false;
        files.HorizontalScrollbar = true;
        files.SelectionMode = SelectionMode.MultiExtended;
        files.DisplayMember = "Name";
        files.AccessibleName = "待处理图片";
        files.SelectedIndexChanged += delegate { UpdatePreview(); };
        middle.Controls.Add(files, 0, 0);

        var previewPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        previewPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        previewPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        preview.Dock = DockStyle.Fill;
        preview.SizeMode = PictureBoxSizeMode.Zoom;
        preview.BackColor = Color.FromArgb(225, 232, 240);
        preview.AccessibleName = "原图预览";
        dimensions.AutoSize = true;
        dimensions.Padding = new Padding(0, 5, 0, 3);
        previewPanel.Controls.Add(preview, 0, 0);
        previewPanel.Controls.Add(dimensions, 0, 1);
        middle.Controls.Add(previewPanel, 1, 0);
        layout.Controls.Add(middle, 0, 2);

        ConfigureCombo(modeBox, "调整方式", 135, "等比缩放", "拉伸到指定尺寸", "居中裁剪");
        ConfigureCombo(formatBox, "导出格式", 115, "原格式", "PNG", "JPG", "BMP");
        widthBox.Width = heightBox.Width = 62;
        widthBox.MaxLength = heightBox.MaxLength = 5;
        widthBox.AccessibleName = "宽度（像素）";
        heightBox.AccessibleName = "高度（像素）";
        lastEditedDimension = widthBox;
        layout.Controls.Add(Row(LabelFor("宽 px"), widthBox, LabelFor("高 px"), heightBox,
                                LabelFor("方式"), modeBox, LabelFor("格式"), formatBox), 0, 3);

        hint.AutoSize = true;
        hint.Padding = new Padding(3, 0, 0, 4);
        hint.ForeColor = Color.FromArgb(58, 75, 99);
        layout.Controls.Add(hint, 0, 4);
        modeBox.SelectedIndexChanged += delegate {
            if (modeBox.SelectedIndex == (int)ResizeMode.Fit && String.IsNullOrWhiteSpace(lastEditedDimension.Text))
                lastEditedDimension = OtherDimension;
            UpdateDimensions();
        };
        widthBox.TextChanged += DimensionEdited;
        heightBox.TextChanged += DimensionEdited;

        var folderRow = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3 };
        folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        folderBox.Dock = DockStyle.Fill;
        folderBox.AccessibleName = "导出文件夹";
        folderRow.Controls.Add(LabelFor("导出到"), 0, 0);
        folderRow.Controls.Add(folderBox, 1, 0);
        folderRow.Controls.Add(ActionButton("浏览…", ChooseFolder), 2, 0);
        layout.Controls.Add(folderRow, 0, 5);

        var export = ActionButton("批量导出", ExportAll);
        export.BackColor = Color.FromArgb(26, 82, 160);
        export.ForeColor = Color.White;
        export.FlatStyle = FlatStyle.Flat;
        export.FlatAppearance.BorderSize = 0;
        status.AutoSize = true;
        status.Padding = new Padding(5, 7, 0, 0);
        layout.Controls.Add(Row(export, status), 0, 6);

        EnableDrop(this);
        EnableDrop(files);
        EnableDrop(preview);
        FormClosing += delegate(object sender, FormClosingEventArgs args) { args.Cancel = working; };
        FormClosed += delegate { if (preview.Image != null) preview.Image.Dispose(); };
        UpdateDimensions();
    }

    private static Label LabelFor(string text)
    {
        return new Label { Text = text, AutoSize = true, Margin = new Padding(3, 8, 3, 3) };
    }

    private static Button ActionButton(string text, EventHandler click)
    {
        var button = new Button { Text = text, AutoSize = true, Padding = new Padding(8, 3, 8, 3) };
        button.Click += click;
        return button;
    }

    private static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false };
        row.Controls.AddRange(controls);
        return row;
    }

    private static void ConfigureCombo(ComboBox combo, string name, int width, params string[] items)
    {
        combo.AccessibleName = name;
        combo.DropDownStyle = ComboBoxStyle.DropDownList;
        combo.Width = width;
        combo.Items.AddRange(items);
        combo.SelectedIndex = 0;
    }

    private void EnableDrop(Control control)
    {
        control.AllowDrop = true;
        control.DragEnter += delegate(object sender, DragEventArgs args) {
            args.Effect = !working && args.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        };
        control.DragDrop += delegate(object sender, DragEventArgs args) {
            if (!working && args.Data.GetDataPresent(DataFormats.FileDrop))
                AddPaths((string[])args.Data.GetData(DataFormats.FileDrop));
        };
    }

    private void AddFiles(object sender, EventArgs args)
    {
        using (var dialog = new OpenFileDialog { Multiselect = true, Filter = "图片 (*.jpg;*.jpeg;*.png;*.bmp)|*.jpg;*.jpeg;*.png;*.bmp" })
            if (dialog.ShowDialog(this) == DialogResult.OK) AddPaths(dialog.FileNames);
    }

    private void AddPaths(IEnumerable<string> paths)
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (FileInfo file in files.Items) existing.Add(file.FullName);
        int skipped = 0;
        foreach (string path in paths)
        {
            string extension = Path.GetExtension(path).ToLowerInvariant();
            if (!File.Exists(path) || (extension != ".jpg" && extension != ".jpeg" && extension != ".png" && extension != ".bmp"))
            {
                skipped++;
                continue;
            }
            if (!existing.Add(path)) continue;
            files.Items.Add(new FileInfo(path));
            if (String.IsNullOrWhiteSpace(folderBox.Text))
                folderBox.Text = Path.Combine(Path.GetDirectoryName(path), "调整后的图片");
        }
        if (files.SelectedIndex < 0 && files.Items.Count > 0) files.SelectedIndex = 0;
        status.Text = "共 " + files.Items.Count + " 张" + (skipped == 0 ? "" : "，已跳过 " + skipped + " 个不支持的项目");
    }

    private void RemoveSelected(object sender, EventArgs args)
    {
        for (int index = files.SelectedIndices.Count - 1; index >= 0; index--)
            files.Items.RemoveAt(files.SelectedIndices[index]);
        if (files.SelectedIndex < 0 && files.Items.Count > 0) files.SelectedIndex = 0;
        UpdatePreview();
        status.Text = "共 " + files.Items.Count + " 张";
    }

    private void UpdatePreview()
    {
        var previous = preview.Image;
        preview.Image = null;
        if (previous != null) previous.Dispose();
        var file = files.SelectedItem as FileInfo;
        if (file != null)
        {
            try { preview.Image = ImageResize.Load(file.FullName); }
            catch (Exception) { }
        }
        UpdateDimensions();
    }

    private TextBox OtherDimension
    {
        get { return lastEditedDimension == widthBox ? heightBox : widthBox; }
    }

    private void DimensionEdited(object sender, EventArgs args)
    {
        if (fillingDimension) return;
        lastEditedDimension = (TextBox)sender;
        UpdateDimensions();
    }

    private static bool ReadDimension(TextBox field, out int value)
    {
        value = 0;
        string input = field.Text.Trim();
        return input.Length == 0 || (Int32.TryParse(input, out value) && value >= 1 && value <= 20000);
    }

    private bool ReadSize(out int width, out int height)
    {
        if (modeBox.SelectedIndex == (int)ResizeMode.Fit)
        {
            int value;
            bool valid = ReadDimension(lastEditedDimension, out value);
            width = lastEditedDimension == widthBox ? value : 0;
            height = lastEditedDimension == heightBox ? value : 0;
            return valid && value > 0;
        }
        bool widthValid = ReadDimension(widthBox, out width);
        bool heightValid = ReadDimension(heightBox, out height);
        return widthValid && heightValid && width > 0 && height > 0;
    }

    private void UpdateDimensions()
    {
        var mode = (ResizeMode)modeBox.SelectedIndex;
        hint.Text = mode == ResizeMode.Fit ? "输入宽或高，另一项按选中图片自动填写。批量导出以最后编辑的一边为准。"
            : mode == ResizeMode.Stretch ? "填写宽和高。图片会拉伸到指定尺寸。" : "填写宽和高。图片会等比缩放，再从中心裁切。";

        int width, height;
        bool valid = ReadSize(out width, out height);
        Size target = preview.Image != null && valid ? ImageResize.Target(preview.Image.Size, width, height, mode) : Size.Empty;
        if (mode == ResizeMode.Fit)
        {
            fillingDimension = true;
            try
            {
                int calculated = lastEditedDimension == widthBox ? target.Height : target.Width;
                OtherDimension.Text = target.IsEmpty ? "" : calculated.ToString();
            }
            finally { fillingDimension = false; }
        }

        if (preview.Image == null)
        {
            dimensions.Text = files.SelectedItem == null ? "选择一张图片查看尺寸" : "无法读取这张图片";
            return;
        }
        Size source = preview.Image.Size;
        dimensions.Text = "原图 " + source.Width + " × " + source.Height + " px";
        if (!target.IsEmpty)
            dimensions.Text += "  →  输出 " + target.Width + " × " + target.Height + " px";
    }

    private void ChooseFolder(object sender, EventArgs args)
    {
        using (var dialog = new FolderBrowserDialog { Description = "选择导出文件夹", SelectedPath = folderBox.Text })
            if (dialog.ShowDialog(this) == DialogResult.OK) folderBox.Text = dialog.SelectedPath;
    }

    private async void ExportAll(object sender, EventArgs args)
    {
        if (files.Items.Count == 0) { status.Text = "请先添加图片。"; return; }
        int width, height;
        if (!ReadSize(out width, out height)) { status.Text = "请按所选方式输入 1–20000 之间的整数尺寸。"; return; }
        string folder = folderBox.Text.Trim();
        if (folder.Length == 0) { status.Text = "请选择导出文件夹。"; return; }
        try { folder = Directory.CreateDirectory(folder).FullName; }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "无法创建导出文件夹"); return; }

        var paths = new List<FileInfo>();
        foreach (FileInfo file in files.Items) paths.Add(file);
        var mode = (ResizeMode)modeBox.SelectedIndex;
        var format = (OutputFormat)formatBox.SelectedIndex;
        working = true;
        layout.Enabled = false;
        var failures = new List<string>();
        int success = 0;
        try
        {
            foreach (FileInfo file in paths)
            {
                status.Text = "正在导出 " + (success + failures.Count + 1) + " / " + paths.Count;
                try
                {
                    await Task.Run(() => ImageResize.Export(file.FullName, folder, width, height, mode, format));
                    success++;
                }
                catch (Exception ex) { failures.Add(file.Name + "：" + ex.Message); }
            }
        }
        finally
        {
            working = false;
            layout.Enabled = true;
        }
        status.Text = "已导出 " + success + " 张" + (failures.Count == 0 ? "" : "，失败 " + failures.Count + " 张");
        if (failures.Count > 0)
        {
            string details = String.Join(Environment.NewLine, failures.GetRange(0, Math.Min(8, failures.Count)));
            if (failures.Count > 8) details += Environment.NewLine + "另有 " + (failures.Count - 8) + " 张失败。";
            MessageBox.Show(this, details, status.Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        if (success > 0 && MessageBox.Show(this, "打开导出文件夹？", status.Text, MessageBoxButtons.YesNo,
                                           MessageBoxIcon.Information) == DialogResult.Yes)
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder) { UseShellExecute = true }); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "无法打开文件夹"); }
        }
    }
}
