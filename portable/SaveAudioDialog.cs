using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace AudioCut
{
    internal sealed class SaveAudioDialog : Form
    {
        readonly Style ui;
        readonly TextBox name, folder;
        readonly ComboBox format;
        readonly CheckBox tags;
        readonly Label targetLabel;
        readonly string original;
        internal string Target;
        internal bool Keep { get { return tags.Checked; } }
        internal bool Replace;

        internal SaveAudioDialog(Style style, AudioFile file)
        {
            ui = style;
            Text = "保存音频";
            BackColor = ui.Background;
            ForeColor = ui.Text;
            MinimizeBox = MaximizeBox = ShowInTaskbar = false;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(ui.Px(510),ui.Px(455));
            Font = new Font("Microsoft YaHei UI", 9.75f);
            original = file.Extension;
            Add(new Label { Text = "文件名" },28,22,450,23);
            name = Field(Path.GetFileNameWithoutExtension(file.Source)+"_edit",28,51,454);
            Add(new Label { Text = "文件格式" },28,100,450,23);
            format = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat,
                BackColor = ui.Surface, ForeColor = ui.Text, AccessibleName = "文件格式" };
            Add(format,28,129,454,32);
            format.Items.Add("与源一致 ("+original+")");
            foreach (string ext in AudioFile.Formats) format.Items.Add(ext.Substring(1).ToUpperInvariant()+"  ("+ext+")");
            format.SelectedIndex = 0;
            Add(new Label { Text = "保存到" },28,178,450,23);
            folder = Field(Path.GetDirectoryName(file.Source),28,207,372);
            var browse = new ActionButton(ui,"","浏览…",delegate {
                using (var dlg = new FolderBrowserDialog { SelectedPath = folder.Text, Description = "选择保存目录" })
                    if (dlg.ShowDialog(this) == DialogResult.OK) folder.Text = dlg.SelectedPath;
            });
            Add(browse,410,202,72,36);
            tags = new CheckBox { Text = "保留 metadata（元数据）", Checked = true };
            Add(tags,28,255,454,26);
            Add(new Label { Text = "保留目标格式支持的常用标签，部分格式支持封面。", ForeColor = ui.Muted },28,286,454,25);
            targetLabel = new Label { ForeColor = ui.Muted, AutoEllipsis = true, UseMnemonic = false };
            Add(targetLabel,28,322,454,56);
            var cancel = new ActionButton(ui,"","取消",delegate { DialogResult = DialogResult.Cancel; });
            var commit = new ActionButton(ui,"save","保存音频",Confirm) { Primary = true };
            Add(cancel,300,391,64,38);
            Add(commit,374,391,108,38);
            AcceptButton = commit;
            CancelButton = cancel;
            name.TextChanged += Preview;
            folder.TextChanged += Preview;
            format.SelectedIndexChanged += Preview;
            Preview(null,null);
            Shown += delegate { name.SelectAll(); name.Focus(); };
        }

        void Add(Control control, int x, int y, int width, int height)
        {
            control.SetBounds(ui.Px(x),ui.Px(y),ui.Px(width),ui.Px(height));
            Controls.Add(control);
        }

        TextBox Field(string value, int x, int y, int width)
        {
            var field = new TextBox { Text = value, BackColor = ui.Surface, ForeColor = ui.Text,
                BorderStyle = BorderStyle.FixedSingle };
            Add(field,x,y,width,30);
            return field;
        }

        void Preview(object sender, EventArgs e)
        {
            string ext = format.SelectedIndex == 0 ? original : AudioFile.Formats[format.SelectedIndex-1];
            string leaf = name.Text.Trim().TrimEnd('.');
            Target = null;
            try
            {
                if (leaf.Length > 0 && leaf.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
                    Directory.Exists(folder.Text.Trim()))
                {
                    if (!leaf.EndsWith(ext,StringComparison.OrdinalIgnoreCase)) leaf += ext;
                    Target = Path.GetFullPath(Path.Combine(folder.Text.Trim(),leaf));
                }
            }
            catch (ArgumentException) { }
            catch (IOException) { }
            catch (NotSupportedException) { }
            targetLabel.Text = Target == null ? "请检查文件名及保存目录。" : "目标文件  " + Target;
        }

        void Confirm(object sender, EventArgs e)
        {
            Preview(sender,e);
            if (Target == null) { MessageBox.Show(this,"请输入有效的文件名和目录。",Text); return; }
            Replace = File.Exists(Target);
            if (Replace && MessageBox.Show(this,"文件已存在，确认覆盖？\n"+Target,Text,MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            DialogResult = DialogResult.OK;
        }
    }
}
