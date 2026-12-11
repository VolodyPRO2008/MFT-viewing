using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace MftViewer
{
    public class MainForm : Form
    {
        const string Css = @"
body { font-family: 'Segoe UI', Arial, sans-serif; font-size: 15px; line-height: 1.5; color: #222; background: #fff; margin: 0; padding: 18px 24px; }
.qhead { color: #1f3a5f; font-size: 12px; font-weight: 700; letter-spacing: .05em; text-transform: uppercase; }
.kind { color: #8a8a8a; font-size: 12px; margin: 2px 0 14px; }
.qtext { font-size: 16px; font-weight: 600; margin: 0 0 12px; }
.f { vertical-align: middle; border: 0; }
.fig { margin: 8px 0 16px; }
.sec { color: #1f3a5f; font-weight: 700; margin: 16px 0 6px; }
.ans { margin: 5px 0; padding-left: 24px; text-indent: -20px; }
.ans .tick { color: #1e7b34; font-weight: 700; }
.ans.ok { color: #1e7b34; }
.ans.bad { color: #555; }
.ans.bad .bul { color: #999; }
.ans b { color: #1e7b34; }
ol.order { margin: 6px 0 0 26px; padding: 0; }
ol.order li { margin: 3px 0; }
table.pairs { border-collapse: collapse; margin: 4px 0 0 6px; }
table.pairs td { padding: 4px 12px 4px 0; vertical-align: middle; }
.arrow { color: #1e7b34; font-weight: 700; }
.note { color: #8a8a8a; font-size: 13px; margin-top: 12px; }
.empty { color: #8a8a8a; margin-top: 60px; text-align: center; }
h1 { font-size: 22px; color: #1f3a5f; margin: 0 0 4px; }
.meta { color: #8a8a8a; font-size: 13px; margin-bottom: 22px; }
.qblock { margin: 0 0 26px; padding-bottom: 18px; border-bottom: 1px solid #e6e6e6; }
@media print { .qblock { page-break-inside: avoid; } body { padding: 0; } }
";

        readonly string initialFile;

        MenuStrip menu;
        Panel topPanel;
        Button openButton;
        Label fileLabel;
        Label searchLabel;
        TextBox searchBox;
        Label hint;
        SplitContainer split;
        ListBox questionList;
        WebBrowser contentBox;
        StatusStrip statusStrip;
        ToolStripStatusLabel statusLabel;

        MtfTest test;
        string currentPath;

        static readonly Color ColorMuted = Color.FromArgb(120, 120, 120);

        public MainForm(string initialFile)
        {
            this.initialFile = initialFile;

            Text = "Просмотр тестов MyTestX (.mtf)";
            ClientSize = new Size(1120, 760);
            MinimumSize = new Size(880, 600);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9F);
            AllowDrop = true;

            DragEnter += MainForm_DragEnter;
            DragDrop += MainForm_DragDrop;

            BuildInterface();
            ShowEmptyContent("Откройте файл .mtf (или .mft): «Файл → Открыть» или перетащите его в окно.");
            UpdateStatus("Откройте файл .mtf (или .mft): «Файл → Открыть» или перетащите его в окно.");
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);

            try
            {
                split.SplitterDistance = 340;
            }
            catch (Exception)
            {
            }

            if (!string.IsNullOrEmpty(initialFile) && File.Exists(initialFile))
            {
                OpenFile(initialFile);
            }
        }

        void BuildInterface()
        {
            menu = new MenuStrip();

            ToolStripMenuItem fileMenu = new ToolStripMenuItem("Файл");
            fileMenu.DropDownItems.Add("Открыть…", null, delegate { OpenDialog(); });
            fileMenu.DropDownItems.Add("Экспорт в HTML…", null, delegate { ExportHtml(); });
            fileMenu.DropDownItems.Add(new ToolStripSeparator());
            fileMenu.DropDownItems.Add("Выход", null, delegate { Close(); });

            ToolStripMenuItem helpMenu = new ToolStripMenuItem("Справка");
            helpMenu.DropDownItems.Add("О программе", null, delegate { ShowAbout(); });

            menu.Items.Add(fileMenu);
            menu.Items.Add(helpMenu);
            MainMenuStrip = menu;

            topPanel = new Panel();
            topPanel.Dock = DockStyle.Top;
            topPanel.Height = 74;

            openButton = new Button();
            openButton.Text = "Открыть файл…";
            openButton.Location = new Point(8, 8);
            openButton.Size = new Size(128, 28);
            openButton.Click += delegate { OpenDialog(); };

            fileLabel = new Label();
            fileLabel.Text = "Файл не выбран.";
            fileLabel.AutoEllipsis = true;
            fileLabel.Location = new Point(146, 12);
            fileLabel.Size = new Size(920, 20);
            fileLabel.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            fileLabel.ForeColor = ColorMuted;

            searchLabel = new Label();
            searchLabel.Text = "Поиск:";
            searchLabel.AutoSize = true;
            searchLabel.Location = new Point(8, 47);
            searchLabel.ForeColor = ColorMuted;

            searchBox = new TextBox();
            searchBox.Location = new Point(60, 44);
            searchBox.Size = new Size(360, 23);
            searchBox.TextChanged += delegate { FillQuestionList(); };
            searchBox.Anchor = AnchorStyles.Top | AnchorStyles.Left;

            hint = new Label();
            hint.Text = "фильтр по тексту вопроса";
            hint.AutoSize = true;
            hint.Location = new Point(428, 47);
            hint.ForeColor = ColorMuted;
            hint.Font = new Font("Segoe UI", 8.5F);
            hint.Anchor = AnchorStyles.Top | AnchorStyles.Left;

            topPanel.Controls.Add(openButton);
            topPanel.Controls.Add(fileLabel);
            topPanel.Controls.Add(searchLabel);
            topPanel.Controls.Add(searchBox);
            topPanel.Controls.Add(hint);

            questionList = new ListBox();
            questionList.Dock = DockStyle.Fill;
            questionList.IntegralHeight = false;
            questionList.BorderStyle = BorderStyle.None;
            questionList.Font = new Font("Segoe UI", 9.5F);
            questionList.SelectedIndexChanged += delegate { ShowSelectedQuestion(); };

            contentBox = new WebBrowser();
            contentBox.Dock = DockStyle.Fill;
            contentBox.ScriptErrorsSuppressed = true;
            contentBox.AllowWebBrowserDrop = false;
            contentBox.IsWebBrowserContextMenuEnabled = false;
            contentBox.WebBrowserShortcutsEnabled = true;

            Panel listHost = new Panel();
            listHost.Dock = DockStyle.Fill;
            listHost.Padding = new Padding(8, 6, 4, 6);
            listHost.Controls.Add(questionList);

            Panel contentHost = new Panel();
            contentHost.Dock = DockStyle.Fill;
            contentHost.Padding = new Padding(0);
            contentHost.Controls.Add(contentBox);

            split = new SplitContainer();
            split.Dock = DockStyle.Fill;
            split.FixedPanel = FixedPanel.Panel1;
            split.SplitterWidth = 4;
            split.Panel1.Controls.Add(listHost);
            split.Panel2.Controls.Add(contentHost);

            statusStrip = new StatusStrip();
            statusLabel = new ToolStripStatusLabel();
            statusLabel.Spring = true;
            statusLabel.TextAlign = ContentAlignment.MiddleLeft;
            statusStrip.Items.Add(statusLabel);

            Controls.Add(split);
            Controls.Add(topPanel);
            Controls.Add(menu);
            Controls.Add(statusStrip);

            Resize += delegate
            {
                fileLabel.Width = Math.Max(100, topPanel.ClientSize.Width - 154);
            };
        }

        void MainForm_DragEnter(object sender, DragEventArgs e)
        {
            if (e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effect = DragDropEffects.Copy;
            }
        }

        void MainForm_DragDrop(object sender, DragEventArgs e)
        {
            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];

            if (files != null && files.Length > 0)
            {
                OpenFile(files[0]);
            }
        }

        void OpenDialog()
        {
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "Открыть тест MyTestX";
                dialog.Filter = "Тесты MyTestX (*.mtf;*.mft)|*.mtf;*.mft|Все файлы (*.*)|*.*";

                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    OpenFile(dialog.FileName);
                }
            }
        }

        void OpenFile(string path)
        {
            try
            {
                Cursor = Cursors.WaitCursor;
                MtfTest loaded = MtfReader.Load(path);

                if (loaded.Questions.Count == 0)
                {
                    MessageBox.Show(this,
                        "Файл открыт, но вопросы не найдены.\n" +
                        "Возможно, это другой формат или тест защищён паролем.",
                        "Просмотр MFT", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                test = loaded;
                currentPath = path;
                fileLabel.Text = path;
                Text = "Просмотр тестов MyTestX — " + Path.GetFileName(path);
                FillQuestionList();

                int figures = 0;

                foreach (MtfQuestion q in test.Questions)
                {
                    figures += q.Figures.Count;
                }

                string version = string.IsNullOrEmpty(test.Version)
                    ? string.Empty
                    : " · формат " + test.Version;

                UpdateStatus("Вопросов: " + test.Questions.Count +
                             " · рисунков: " + figures + version + ".");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this,
                    "Не удалось открыть файл:\n\n" + ex.Message,
                    "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                Cursor = Cursors.Default;
            }
        }

        void FillQuestionList()
        {
            if (questionList == null)
            {
                return;
            }

            string filter = searchBox == null ? string.Empty : searchBox.Text.Trim();
            int keep = -1;
            QuestionItem selected = questionList.SelectedItem as QuestionItem;

            if (selected != null)
            {
                keep = selected.Index;
            }

            questionList.BeginUpdate();
            questionList.Items.Clear();

            if (test != null)
            {
                for (int i = 0; i < test.Questions.Count; i++)
                {
                    MtfQuestion q = test.Questions[i];
                    string text = q.Content.PlainText;

                    if (filter.Length > 0 &&
                        text.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        continue;
                    }

                    string line = text.Replace("\r", " ").Replace("\n", " ").Trim();

                    if (line.Length == 0)
                    {
                        line = "(вопрос без текста)";
                    }

                    line = (i + 1) + ".  " + line;

                    if (line.Length > 110)
                    {
                        line = line.Substring(0, 110) + "…";
                    }

                    questionList.Items.Add(new QuestionItem(line, i));
                }
            }

            questionList.EndUpdate();

            int visible = questionList.Items.Count;

            if (test != null && filter.Length > 0)
            {
                UpdateStatus("Показано вопросов: " + visible + " из " + test.Questions.Count + ".");
            }

            if (visible > 0)
            {
                int select = 0;

                for (int i = 0; i < questionList.Items.Count; i++)
                {
                    if (((QuestionItem)questionList.Items[i]).Index == keep)
                    {
                        select = i;
                        break;
                    }
                }

                questionList.SelectedIndex = select;
                ShowSelectedQuestion();
            }
            else
            {
                ShowEmptyContent(filter.Length > 0
                    ? "Ничего не найдено по запросу «" + filter + "»."
                    : "Откройте файл .mtf (или .mft), чтобы увидеть вопросы.");
            }
        }

        void ShowSelectedQuestion()
        {
            QuestionItem item = questionList.SelectedItem as QuestionItem;

            if (item == null || test == null)
            {
                return;
            }

            ShowQuestion(item.Index);
        }

        void ShowQuestion(int index)
        {
            if (test == null || index < 0 || index >= test.Questions.Count)
            {
                return;
            }

            contentBox.DocumentText = BuildQuestionHtml(index);
        }

        string BuildQuestionHtml(int index)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("<!DOCTYPE html><html><head><meta charset=\"utf-8\">");
            sb.Append("<meta http-equiv=\"X-UA-Compatible\" content=\"IE=edge\">");
            sb.Append("<title>Вопрос ").Append(index + 1).Append("</title>");
            sb.Append("<style>").Append(Css).Append("</style></head><body>");
            sb.Append(QuestionBody(test.Questions[index], index, true));
            sb.Append("</body></html>");
            return sb.ToString();
        }

        string QuestionBody(MtfQuestion q, int index, bool withTotal)
        {
            StringBuilder sb = new StringBuilder();

            sb.Append("<div class=\"qhead\">Вопрос ").Append(index + 1);

            if (withTotal)
            {
                sb.Append(" из ").Append(test.Questions.Count);
            }

            sb.Append("</div>");
            sb.Append("<div class=\"kind\">").Append(HtmlEscape(q.KindName));

            if (q.HasImage)
            {
                sb.Append(" · с рисунком");
            }

            sb.Append("</div>");
            sb.Append("<div class=\"qtext\">");

            if (q.Content.IsEmpty)
            {
                sb.Append("<span class=\"note\">(вопрос без текста)</span>");
            }
            else
            {
                sb.Append(ContentHtml(q.Content));
            }

            sb.Append("</div>");

            foreach (MtfImage figure in q.Figures)
            {
                sb.Append(FigureHtml(figure));
            }

            switch (q.Type)
            {
                case 3:
                    sb.Append("<div class=\"sec\">Правильная последовательность:</div>");
                    sb.Append("<ol class=\"order\">");

                    foreach (MtfContent item in q.Order)
                    {
                        sb.Append("<li>").Append(ContentHtml(item)).Append("</li>");
                    }

                    sb.Append("</ol>");
                    break;

                case 4:
                    sb.Append("<div class=\"sec\">Правильное соответствие:</div>");
                    sb.Append("<table class=\"pairs\">");

                    foreach (MtfPair pair in q.Pairs)
                    {
                        sb.Append("<tr><td>").Append(ContentHtml(pair.Left));
                        sb.Append("</td><td class=\"arrow\">→</td><td>");
                        sb.Append(ContentHtml(pair.Right)).Append("</td></tr>");
                    }

                    sb.Append("</table>");
                    break;

                case 6:
                    sb.Append("<div class=\"sec\">Правильный ответ:</div>");

                    if (!string.IsNullOrEmpty(q.NumericAnswer))
                    {
                        sb.Append("<div class=\"ans ok\"><span class=\"tick\">✓</span> <b>")
                          .Append(HtmlEscape(q.NumericAnswer)).Append("</b></div>");
                    }
                    else
                    {
                        sb.Append("<div class=\"note\">Числовой ответ не найден в файле.</div>");
                    }
                    break;

                case 7:
                    if (q.OpenAnswers.Count > 0)
                    {
                        sb.Append("<div class=\"sec\">Правильный ответ:</div>");

                        foreach (string answer in q.OpenAnswers)
                        {
                            sb.Append("<div class=\"ans ok\"><span class=\"tick\">✓</span> <b>")
                              .Append(HtmlEscape(answer)).Append("</b></div>");
                        }
                    }
                    else
                    {
                        sb.Append("<div class=\"note\">Это задание с открытым ответом: " +
                                  "эталонный ответ в файле не сохранён.</div>");
                    }
                    break;

                case 8:
                    sb.Append("<div class=\"sec\">Правильная область на рисунке:</div>");

                    if (q.Mark != null)
                    {
                        sb.Append("<div class=\"note\">Область: (").Append(q.Mark[0])
                          .Append(", ").Append(q.Mark[1]).Append(") — (")
                          .Append(q.Mark[2]).Append(", ").Append(q.Mark[3])
                          .Append("), координаты в пикселях рисунка.</div>");
                    }
                    else
                    {
                        sb.Append("<div class=\"note\">Область ответа не задана.</div>");
                    }
                    break;

                default:
                    if (q.Answers.Count == 0)
                    {
                        sb.Append("<div class=\"note\">Варианты ответа не найдены.</div>");
                        break;
                    }

                    sb.Append("<div class=\"sec\">Варианты ответов (✓ — правильный):</div>");

                    foreach (MtfAnswer answer in q.Answers)
                    {
                        bool ok = answer.Correct;
                        sb.Append("<div class=\"ans ").Append(ok ? "ok" : "bad").Append("\">");

                        if (ok)
                        {
                            sb.Append("<span class=\"tick\">✓</span> ");
                        }
                        else
                        {
                            sb.Append("<span class=\"bul\">•</span> ");
                        }

                        sb.Append(ContentHtml(answer.Content));
                        sb.Append("</div>");
                    }
                    break;
            }

            return sb.ToString();
        }

        string ContentHtml(MtfContent content)
        {
            StringBuilder sb = new StringBuilder();

            foreach (MtfSegment segment in content.Segments)
            {
                if (segment.Image != null)
                {
                    sb.Append("<img class=\"f\" src=\"data:image/png;base64,");
                    sb.Append(segment.Image.Base64);
                    sb.Append("\" width=\"");
                    sb.Append(segment.Image.Width.ToString(CultureInfo.InvariantCulture));
                    sb.Append("\" height=\"");
                    sb.Append(segment.Image.Height.ToString(CultureInfo.InvariantCulture));
                    sb.Append("\" alt=\"\">");
                }
                else
                {
                    string html = HtmlEscape(segment.Text).Replace("\r", "").Replace("\n", "<br>");
                    html = html.Replace(RtfParser.SupOpen.ToString(), "<sup>")
                               .Replace(RtfParser.SupClose.ToString(), "</sup>")
                               .Replace(RtfParser.SubOpen.ToString(), "<sub>")
                               .Replace(RtfParser.SubClose.ToString(), "</sub>");
                    sb.Append(html);
                }
            }

            return sb.ToString();
        }

        string FigureHtml(MtfImage image)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("<div class=\"fig\"><img src=\"data:image/png;base64,");
            sb.Append(image.Base64);
            sb.Append("\" width=\"");
            sb.Append(image.Width.ToString(CultureInfo.InvariantCulture));
            sb.Append("\" style=\"max-width:100%;height:auto\" alt=\"рисунок\"></div>");
            return sb.ToString();
        }

        void ShowEmptyContent(string message)
        {
            contentBox.DocumentText =
                "<!DOCTYPE html><html><head><meta charset=\"utf-8\">" +
                "<meta http-equiv=\"X-UA-Compatible\" content=\"IE=edge\">" +
                "<style>" + Css + "</style></head><body><div class=\"empty\">" +
                HtmlEscape(message) + "</div></body></html>";
        }

        void UpdateStatus(string text)
        {
            statusLabel.Text = text;
        }

        void ExportHtml()
        {
            if (test == null)
            {
                MessageBox.Show(this, "Сначала откройте файл теста.", "Экспорт",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using (SaveFileDialog dialog = new SaveFileDialog())
            {
                dialog.Title = "Экспорт теста в HTML";
                dialog.Filter = "HTML-файл (*.html)|*.html";
                dialog.FileName = SafeFileName(test.Name) + ".html";

                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                try
                {
                    File.WriteAllText(dialog.FileName, BuildFullHtml(), new UTF8Encoding(true));

                    if (MessageBox.Show(this, "Файл сохранён. Открыть его в браузере?", "Экспорт",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                    {
                        Process.Start(dialog.FileName);
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Не удалось сохранить файл:\n\n" + ex.Message,
                        "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        string BuildFullHtml()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("<!DOCTYPE html><html><head><meta charset=\"utf-8\">");
            sb.Append("<meta http-equiv=\"X-UA-Compatible\" content=\"IE=edge\">");
            sb.Append("<title>").Append(HtmlEscape(test.Name)).Append("</title>");
            sb.Append("<style>").Append(Css).Append("</style></head><body>");
            sb.Append("<h1>").Append(HtmlEscape(test.Name)).Append("</h1>");
            sb.Append("<div class=\"meta\">Вопросов: ").Append(test.Questions.Count);

            if (!string.IsNullOrEmpty(test.Version))
            {
                sb.Append(" · формат ").Append(HtmlEscape(test.Version));
            }

            sb.Append("</div>");

            for (int i = 0; i < test.Questions.Count; i++)
            {
                sb.Append("<div class=\"qblock\">");
                sb.Append(QuestionBody(test.Questions[i], i, false));
                sb.Append("</div>");
            }

            sb.Append("</body></html>");
            return sb.ToString();
        }

        void ShowAbout()
        {
            MessageBox.Show(this,
                "Просмотр тестов MyTestX (.mtf / .mft)\n\n" +
                "Открывает незапароленные тесты MyTestX: показывает вопросы, варианты " +
                "ответов, правильные ответы, схемы и формулы.\n\n" +
                "Поддерживаемые типы: одиночный и множественный выбор, порядок, " +
                "соответствие, метка на изображении, числовой ответ, открытый ответ.\n\n" +
                "Файл перетаскивается в окно или открывается через «Файл → Открыть».\n" +
                "Экспорт в HTML сохраняет тест одним файлом вместе с рисунками.",
                "О программе", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        static string HtmlEscape(string text)
        {
            if (text == null)
            {
                return string.Empty;
            }

            return text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;")
                       .Replace("\"", "&quot;");
        }

        static string SafeFileName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return "test";
            }

            foreach (char bad in Path.GetInvalidFileNameChars())
            {
                name = name.Replace(bad, '_');
            }

            return name;
        }

        // Элемент списка вопросов с индексом в тесте.
        class QuestionItem
        {
            readonly string text;
            public readonly int Index;

            public QuestionItem(string text, int index)
            {
                this.text = text;
                Index = index;
            }

            public override string ToString()
            {
                return text;
            }
        }
    }
}
