using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace MftViewer
{
    // Готовое изображение (PNG) для показа в интерфейсе.
    public class MtfImage
    {
        public byte[] Png;
        public int Width;
        public int Height;
        public string Name;

        string base64;

        public string Base64
        {
            get
            {
                if (base64 == null)
                {
                    base64 = Convert.ToBase64String(Png);
                }

                return base64;
            }
        }
    }

    // Кусок содержимого: либо текст, либо картинка.
    public class MtfSegment
    {
        public string Text;
        public MtfImage Image;
    }

    // Текст с встроенными картинками (формулами).
    public class MtfContent
    {
        public readonly List<MtfSegment> Segments = new List<MtfSegment>();
        string plain;

        public void AddText(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            if (Segments.Count > 0)
            {
                MtfSegment last = Segments[Segments.Count - 1];

                if (last.Image == null)
                {
                    last.Text += text;
                    plain = null;
                    return;
                }
            }

            MtfSegment segment = new MtfSegment();
            segment.Text = text;
            Segments.Add(segment);
            plain = null;
        }

        public void AddImage(MtfImage image)
        {
            if (image == null)
            {
                return;
            }

            MtfSegment segment = new MtfSegment();
            segment.Image = image;
            Segments.Add(segment);
            plain = null;
        }

        public void AddRange(MtfContent other)
        {
            foreach (MtfSegment segment in other.Segments)
            {
                if (segment.Image != null)
                {
                    AddImage(segment.Image);
                }
                else
                {
                    AddText(segment.Text);
                }
            }
        }

        public bool HasImages
        {
            get
            {
                foreach (MtfSegment segment in Segments)
                {
                    if (segment.Image != null)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        public bool IsEmpty
        {
            get { return PlainText.Length == 0 && !HasImages; }
        }

        // Сплошной текст без картинок: для списка вопросов и поиска.
        public string PlainText
        {
            get
            {
                if (plain == null)
                {
                    StringBuilder sb = new StringBuilder();

                    foreach (MtfSegment segment in Segments)
                    {
                        if (segment.Image != null)
                        {
                            continue;
                        }

                        if (sb.Length > 0)
                        {
                            sb.Append(' ');
                        }

                        sb.Append(RtfParser.StripMarks(segment.Text));
                    }

                    plain = sb.ToString().Trim();
                }

                return plain;
            }
        }

        // Убирает пустые края, чтобы не было лишних отступов.
        public void TrimOuter()
        {
            while (Segments.Count > 0)
            {
                MtfSegment first = Segments[0];

                if (first.Image == null && first.Text.Trim().Length == 0)
                {
                    Segments.RemoveAt(0);
                }
                else
                {
                    break;
                }
            }

            while (Segments.Count > 0)
            {
                MtfSegment last = Segments[Segments.Count - 1];

                if (last.Image == null && last.Text.Trim().Length == 0)
                {
                    Segments.RemoveAt(Segments.Count - 1);
                }
                else
                {
                    break;
                }
            }

            if (Segments.Count > 0 && Segments[0].Image == null)
            {
                Segments[0].Text = Segments[0].Text.TrimStart();
            }

            if (Segments.Count > 0 && Segments[Segments.Count - 1].Image == null)
            {
                Segments[Segments.Count - 1].Text = Segments[Segments.Count - 1].Text.TrimEnd();
            }

            plain = null;
        }
    }

    // Один вариант ответа.
    public class MtfAnswer
    {
        public MtfContent Content;
        public bool Correct;

        public string Text
        {
            get { return Content.PlainText; }
        }
    }

    // Пара «слева — справа» для вопросов на соответствие.
    public class MtfPair
    {
        public MtfContent Left;
        public MtfContent Right;
    }

    // Разобранный вопрос теста.
    public class MtfQuestion
    {
        public int Type;
        public MtfContent Content;
        public string NumericAnswer;
        public int[] Mark;

        public readonly List<string> OpenAnswers = new List<string>();
        public readonly List<MtfImage> Figures = new List<MtfImage>();
        public readonly List<MtfAnswer> Answers = new List<MtfAnswer>();
        public readonly List<MtfContent> Order = new List<MtfContent>();
        public readonly List<MtfPair> Pairs = new List<MtfPair>();

        public string Text
        {
            get { return Content.PlainText; }
        }

        public bool HasImage
        {
            get { return Figures.Count > 0; }
        }

        public string KindName
        {
            get
            {
                switch (Type)
                {
                    case 1: return "одиночный выбор";
                    case 2: return "множественный выбор";
                    case 3: return "порядок";
                    case 4: return "соответствие";
                    case 6: return "ввод ответа (число)";
                    case 7: return "открытый ответ";
                    case 8: return "метка на изображении";
                    default: return "тип " + Type;
                }
            }
        }
    }

    // Разобранный тест целиком.
    public class MtfTest
    {
        public string FileName;
        public string Name;
        public string Author;
        public string Version;

        public readonly List<MtfQuestion> Questions = new List<MtfQuestion>();
    }

    // Преобразование RTF в текст с картинками.
    static class RtfParser
    {
        // Служебные символы для верхнего и нижнего индекса (10^6, 10^-2).
        public const char SupOpen = '\u0001';
        public const char SupClose = '\u0002';
        public const char SubOpen = '\u0003';
        public const char SubClose = '\u0004';

        public static string StripMarks(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return text;
            }

            if (text.IndexOf(SupOpen) < 0 && text.IndexOf(SupClose) < 0 &&
                text.IndexOf(SubOpen) < 0 && text.IndexOf(SubClose) < 0)
            {
                return text;
            }

            StringBuilder sb = new StringBuilder(text.Length);

            foreach (char c in text)
            {
                if (c == SupOpen || c == SupClose || c == SubOpen || c == SubClose)
                {
                    continue;
                }

                sb.Append(c);
            }

            return sb.ToString();
        }
        static readonly Regex FontTable = new Regex(@"\{\\fonttbl.*?\}\}", RegexOptions.Singleline);
        static readonly Regex ColorTable = new Regex(@"\{\\colortbl[^}]*\}", RegexOptions.Singleline);
        static readonly Regex StarGroup = new Regex(@"\{\\\*.*?\}", RegexOptions.Singleline);
        static readonly Regex HexEscape = new Regex(@"\\'([0-9a-fA-F]{2})");
        static readonly Regex UnicodeEscape = new Regex(@"\\u(-?\d+)\s?\??");
        static readonly Regex ControlWord = new Regex(@"\\([a-zA-Z]+)-?\d*\s?");
        static readonly Regex Spaces = new Regex(@"[ \t]+");
        static readonly Regex BlankLines = new Regex(@"\n[ \t]*\n+");
        static readonly Regex PicGoalW = new Regex(@"\\picwgoal(\d+)");
        static readonly Regex PicGoalH = new Regex(@"\\pichgoal(\d+)");
        static readonly Regex PicParam = new Regex(@"\\pichgoal\d+");

        static Encoding cp1251;

        static Encoding Cp1251
        {
            get
            {
                if (cp1251 == null)
                {
                    try { cp1251 = Encoding.GetEncoding(1251); }
                    catch (Exception) { cp1251 = Encoding.GetEncoding(1252); }
                }

                return cp1251;
            }
        }

        public static MtfContent Parse(string rtf)
        {
            MtfContent content = new MtfContent();

            if (string.IsNullOrEmpty(rtf))
            {
                return content;
            }

            int i = 0;
            int textStart = 0;

            while (i < rtf.Length)
            {
                int start = FindGroup(rtf, i);

                if (start < 0)
                {
                    break;
                }

                int end = MatchBrace(rtf, start);

                if (end < 0)
                {
                    break;
                }

                AddText(content, rtf.Substring(textStart, start - textStart));
                string group = rtf.Substring(start, end - start + 1);

                if (group.StartsWith("{\\pict", StringComparison.Ordinal))
                {
                    AddPicture(content, group);
                }
                else
                {
                    AddObject(content, group);
                }

                i = end + 1;
                textStart = i;
            }

            if (textStart < rtf.Length)
            {
                AddText(content, rtf.Substring(textStart));
            }

            content.TrimOuter();
            return content;
        }

        static void AddText(MtfContent content, string fragment)
        {
            if (fragment.Length == 0)
            {
                return;
            }

            content.AddText(RtfToText(fragment, false));
        }

        static void AddObject(MtfContent content, string group)
        {
            int result = group.IndexOf("\\result", StringComparison.Ordinal);

            if (result < 0)
            {
                return;
            }

            int brace = group.LastIndexOf('{', result);

            if (brace < 0)
            {
                return;
            }

            int end = MatchBrace(group, brace);

            if (end < 0)
            {
                return;
            }

            content.AddRange(Parse(group.Substring(brace, end - brace + 1)));
        }

        static void AddPicture(MtfContent content, string group)
        {
            Match goalW = PicGoalW.Match(group);
            Match goalH = PicGoalH.Match(group);
            int w = goalW.Success ? int.Parse(goalW.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
            int h = goalH.Success ? int.Parse(goalH.Groups[1].Value, CultureInfo.InvariantCulture) : 0;

            string hex = ExtractHex(group);

            if (hex == null || hex.Length < 16)
            {
                return;
            }

            byte[] data = FromHex(hex);

            if (data.Length < 8)
            {
                return;
            }

            MtfImage image = null;

            if (group.IndexOf("\\wmetafile", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                image = RenderMetafile(data, w, h);
            }
            else if (group.IndexOf("\\pngblip", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                image = FromPng(data);
            }

            if (image != null)
            {
                content.AddImage(image);
            }
        }

        static string ExtractHex(string group)
        {
            Match param = PicParam.Match(group);

            if (!param.Success)
            {
                return null;
            }

            int start = param.Index + param.Length;
            StringBuilder hex = new StringBuilder(group.Length);

            for (int i = start; i < group.Length; i++)
            {
                char c = group[i];

                if ((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'))
                {
                    hex.Append(c);
                }
            }

            if (hex.Length % 2 != 0)
            {
                hex.Length--;
            }

            return hex.ToString();
        }

        static byte[] FromHex(string hex)
        {
            byte[] data = new byte[hex.Length / 2];

            for (int i = 0; i < data.Length; i++)
            {
                data[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            }

            return data;
        }

        static MtfImage FromPng(byte[] data)
        {
            if (data.Length < 24)
            {
                return null;
            }

            int width = BigEndian(data, 16);
            int height = BigEndian(data, 20);

            if (width <= 0 || height <= 0 || width > 20000 || height > 20000)
            {
                return null;
            }

            MtfImage image = new MtfImage();
            image.Png = data;
            image.Width = width;
            image.Height = height;
            return image;
        }

        // WMF-предпросмотр формулы -> PNG. Размер берём из picwgoal/pichgoal (твипы).
        static MtfImage RenderMetafile(byte[] data, int goalW, int goalH)
        {
            try
            {
                using (MemoryStream input = new MemoryStream(data))
                using (Metafile meta = new Metafile(input))
                {
                    int width = goalW > 0
                        ? goalW / 15
                        : Math.Max(8, (int)Math.Round(meta.Width * 96.0 / Math.Max(1.0, meta.HorizontalResolution)));
                    int height = goalH > 0
                        ? goalH / 15
                        : Math.Max(8, (int)Math.Round(meta.Height * 96.0 / Math.Max(1.0, meta.VerticalResolution)));

                    if (width < 6) width = 6;
                    if (height < 6) height = 6;
                    if (width > 2400) width = 2400;
                    if (height > 900) height = 900;

                    const int Scale = 3;

                    using (Bitmap bitmap = new Bitmap(width * Scale, height * Scale, PixelFormat.Format32bppArgb))
                    {
                        using (Graphics g = Graphics.FromImage(bitmap))
                        {
                            g.Clear(Color.Transparent);
                            g.SmoothingMode = SmoothingMode.AntiAlias;
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            g.CompositingQuality = CompositingQuality.HighQuality;
                            g.DrawImage(meta, new Rectangle(0, 0, bitmap.Width, bitmap.Height));
                        }

                        MtfImage image = new MtfImage();
                        image.Width = width;
                        image.Height = height;

                        using (MemoryStream output = new MemoryStream())
                        {
                            bitmap.Save(output, ImageFormat.Png);
                            image.Png = output.ToArray();
                        }

                        return image;
                    }
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        static int BigEndian(byte[] data, int offset)
        {
            return (data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3];
        }

        static int FindGroup(string s, int start)
        {
            for (int i = start; i + 5 < s.Length; i++)
            {
                if (s[i] != '{')
                {
                    continue;
                }

                if (string.CompareOrdinal(s, i, "{\\pict", 0, 6) == 0 ||
                    string.CompareOrdinal(s, i, "{\\object", 0, 8) == 0)
                {
                    return i;
                }
            }

            return -1;
        }

        static int MatchBrace(string s, int start)
        {
            int depth = 0;

            for (int i = start; i < s.Length; i++)
            {
                char c = s[i];

                if (c == '\\')
                {
                    i++;
                    continue;
                }

                if (c == '{')
                {
                    depth++;
                }
                else if (c == '}')
                {
                    depth--;

                    if (depth == 0)
                    {
                        return i;
                    }
                }
            }

            return -1;
        }

        // RTF -> простой текст. trim=false сохраняет пробелы по краям фрагмента.
        public static string RtfToText(string rtf, bool trim)
        {
            rtf = FontTable.Replace(rtf, string.Empty);
            rtf = ColorTable.Replace(rtf, string.Empty);
            rtf = StarGroup.Replace(rtf, string.Empty);

            rtf = HexEscape.Replace(rtf, delegate(Match m)
            {
                byte value = Convert.ToByte(m.Groups[1].Value, 16);
                return Cp1251.GetString(new[] { value });
            });

            rtf = UnicodeEscape.Replace(rtf, delegate(Match m)
            {
                int code;

                if (int.TryParse(m.Groups[1].Value, out code))
                {
                    return ((char)(code & 0xFFFF)).ToString();
                }

                return string.Empty;
            });

            rtf = ControlWord.Replace(rtf, delegate(Match m)
            {
                switch (m.Groups[1].Value.ToLowerInvariant())
                {
                    case "par":
                    case "line":
                        return "\n";
                    case "tab":
                        return "\t";
                    case "ldblquote":
                        return "“";
                    case "rdblquote":
                        return "”";
                    case "lquote":
                        return "‘";
                    case "rquote":
                        return "’";
                    case "emdash":
                        return "—";
                    case "endash":
                        return "–";
                    case "bullet":
                        return "•";
                    case "super":
                        return SupOpen.ToString();
                    case "nosupersub":
                        return SupClose.ToString();
                    case "sub":
                        return SubOpen.ToString();
                    case "nosubscript":
                        return SubClose.ToString();
                    default:
                        return string.Empty;
                }
            });

            rtf = rtf.Replace("\\-", string.Empty);
            rtf = rtf.Replace("\\~", " ");
            rtf = rtf.Replace("\\_", "-");
            rtf = rtf.Replace("\\{", "{");
            rtf = rtf.Replace("\\}", "}");
            rtf = rtf.Replace("{", string.Empty);
            rtf = rtf.Replace("}", string.Empty);
            rtf = rtf.Replace("\r", string.Empty);
            rtf = Spaces.Replace(rtf, " ");
            rtf = BlankLines.Replace(rtf, "\n");
            rtf = BalanceMarks(rtf);

            return trim ? rtf.Trim() : rtf;
        }

        // В RTF верхний/нижний индекс часто заканчивается вместе с абзацем,
        // без \nosupersub, поэтому закрываем теги на переводе строки и в конце.
        // Кроме того, \nosupersub завершает и верхний, и нижний индекс.
        static string BalanceMarks(string text)
        {
            if (text.IndexOf(SupOpen) < 0 && text.IndexOf(SupClose) < 0 &&
                text.IndexOf(SubOpen) < 0 && text.IndexOf(SubClose) < 0)
            {
                return text;
            }

            StringBuilder sb = new StringBuilder(text.Length + 8);
            bool sup = false;
            bool sub = false;

            foreach (char c in text)
            {
                if (c == SupOpen)
                {
                    if (!sup && !sub)
                    {
                        sup = true;
                        sb.Append(c);
                    }
                }
                else if (c == SubOpen)
                {
                    if (!sup && !sub)
                    {
                        sub = true;
                        sb.Append(c);
                    }
                }
                else if (c == SupClose || c == SubClose)
                {
                    if (sub)
                    {
                        sb.Append(SubClose);
                        sub = false;
                    }
                    else if (sup)
                    {
                        sb.Append(SupClose);
                        sup = false;
                    }
                }
                else if (c == '\n')
                {
                    if (sup)
                    {
                        sb.Append(SupClose);
                        sup = false;
                    }

                    if (sub)
                    {
                        sb.Append(SubClose);
                        sub = false;
                    }

                    sb.Append(c);
                }
                else
                {
                    sb.Append(c);
                }
            }

            if (sup)
            {
                sb.Append(SupClose);
            }

            if (sub)
            {
                sb.Append(SubClose);
            }

            return sb.ToString();
        }
    }

    // Чтение файлов MyTestX (.mtf).
    //
    // Формат: весь файл зашифрован потоковым шифром XCrypt, затем идёт
    // заголовок "MyTestX" + версия, а тело сжато zlib. После распаковки
    // тело представляет собой последовательность строк UTF-16 (длина u32 +
    // символы) с двоичными полями между ними; тексты вопросов и ответов — RTF.
    public static class MtfReader
    {
        const int C1 = 0x6CA9;
        const int C2 = 0xCE1C;
        const int SEED = 0x0101;
        const int GAP_MIN = 30;
        const int REF_WINDOW = 700;

        static readonly byte[] RtfMark = Encoding.Unicode.GetBytes("{\\rtf1");
        static readonly byte[] FlagMark = { 0x0A, 0x00, 0x00, 0x00 };
        static readonly byte[] PngMark = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

        static readonly Regex ImageName = new Regex(
            @"^\{[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}\.[A-Za-z0-9]{1,5}$");

        class Blob
        {
            public int Off;
            public int End;
            public int Pre;
            public int Type;
            public MtfContent Content;
        }

        class Item
        {
            public MtfContent Content;
            public bool Marked;
            public int Off;
            public int End;
        }

        class RawQuestion
        {
            public int Type;
            public MtfContent Content;
            public int TextEnd;
            public int LastEnd;
            public int NextOff;
            public string NumericAnswer;
            public int[] Mark;

            public readonly List<string> OpenAnswers = new List<string>();
            public readonly List<Item> Items = new List<Item>();
            public readonly List<MtfImage> Figures = new List<MtfImage>();
            public readonly List<MtfAnswer> Answers = new List<MtfAnswer>();
            public readonly List<MtfContent> Order = new List<MtfContent>();
            public readonly List<MtfPair> Pairs = new List<MtfPair>();
        }

        public static MtfTest Load(string path)
        {
            byte[] rawBytes = File.ReadAllBytes(path);
            byte[] dec = Decrypt(rawBytes);

            if (dec.Length < 18)
            {
                throw new InvalidDataException("Файл слишком короткий и не похож на тест MyTestX.");
            }

            string magic = Encoding.Unicode.GetString(dec, 0, 14);

            if (!magic.StartsWith("MyTestX", StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    "Это не файл MyTestX (.mtf) или тест защищён паролем. " +
                    "Просмотрщик открывает незапароленные тесты.");
            }

            int vlen = U32(dec, 14);
            string version = string.Empty;

            if (vlen > 0 && 18 + 2 * vlen <= dec.Length)
            {
                version = Encoding.Unicode.GetString(dec, 18, 2 * vlen);
            }

            int z = FindZlib(dec, 18 + 2 * Math.Max(0, vlen));

            if (z < 0)
            {
                throw new InvalidDataException("В файле не найден сжатый блок данных.");
            }

            byte[] body = Inflate(dec, z + 2, dec.Length - z - 2);
            Dictionary<string, MtfImage> images = ReadImages(body);
            List<Blob> blobs = ReadBlobs(body);
            List<RawQuestion> rawQuestions = GroupQuestions(blobs, body);

            MtfTest test = new MtfTest();
            test.FileName = Path.GetFileNameWithoutExtension(path);
            test.Name = test.FileName;
            test.Author = string.Empty;
            test.Version = version;

            foreach (RawQuestion raw in rawQuestions)
            {
                FinishQuestion(raw, body, images);

                if (!IsUsable(raw))
                {
                    continue;
                }

                MtfQuestion q = new MtfQuestion();
                q.Type = raw.Type;
                q.Content = raw.Content;
                q.NumericAnswer = raw.NumericAnswer;
                q.Mark = raw.Mark;
                q.OpenAnswers.AddRange(raw.OpenAnswers);
                q.Answers.AddRange(raw.Answers);
                q.Order.AddRange(raw.Order);
                q.Pairs.AddRange(raw.Pairs);
                q.Figures.AddRange(raw.Figures);
                test.Questions.Add(q);
            }

            return test;
        }

        // Расшифровка файла потоковым шифром XCrypt.
        static byte[] Decrypt(byte[] data)
        {
            byte[] result = new byte[data.Length];
            int state = SEED;

            for (int i = 0; i < data.Length; i++)
            {
                int k = state & 0xFF;
                int x = (data[i] ^ k) & 0xFF;
                result[i] = (byte)x;
                int fb = (x + k) & 0xFF;
                state = (fb * C1 + C2) & 0xFFFF;
            }

            return result;
        }

        static int FindZlib(byte[] data, int preferred)
        {
            if (preferred >= 0 && preferred + 1 < data.Length &&
                data[preferred] == 0x78 && IsZlibSecond(data[preferred + 1]))
            {
                return preferred;
            }

            int[] second = { 0xDA, 0x9C, 0x01, 0x5E };

            foreach (int s in second)
            {
                for (int i = 0; i + 1 < data.Length; i++)
                {
                    if (data[i] == 0x78 && data[i + 1] == s)
                    {
                        return i;
                    }
                }
            }

            return -1;
        }

        static bool IsZlibSecond(byte b)
        {
            return b == 0xDA || b == 0x9C || b == 0x01 || b == 0x5E;
        }

        // Распаковка тела (zlib: пропускаем 2 байта заголовка, дальше deflate).
        static byte[] Inflate(byte[] data, int offset, int count)
        {
            using (MemoryStream input = new MemoryStream(data, offset, count))
            using (DeflateStream deflate = new DeflateStream(input, CompressionMode.Decompress))
            using (MemoryStream output = new MemoryStream())
            {
                byte[] buffer = new byte[81920];

                try
                {
                    int read;

                    while ((read = deflate.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        output.Write(buffer, 0, read);
                    }
                }
                catch (InvalidDataException)
                {
                    // Контрольная сумма zlib в конце может вызвать ошибку,
                    // но сами данные уже прочитаны.
                }

                return output.ToArray();
            }
        }

        // PNG-рисунки лежат в теле отдельными записями [len имени][имя][len][данные].
        static Dictionary<string, MtfImage> ReadImages(byte[] body)
        {
            Dictionary<string, MtfImage> map = new Dictionary<string, MtfImage>(StringComparer.OrdinalIgnoreCase);
            int i = 0;

            while (true)
            {
                int start = Find(body, PngMark, i, body.Length);

                if (start < 0)
                {
                    break;
                }

                i = start + PngMark.Length;
                int dataLen = U32(body, start - 4);

                if (dataLen <= 0 || start + dataLen > body.Length)
                {
                    continue;
                }

                string name = ReadName(body, start - 4);

                if (name == null)
                {
                    continue;
                }

                int width = BigEndian(body, start + 16);
                int height = BigEndian(body, start + 20);

                if (width <= 0 || height <= 0 || width > 20000 || height > 20000)
                {
                    continue;
                }

                byte[] png = new byte[dataLen];
                Array.Copy(body, start, png, 0, dataLen);

                MtfImage image = new MtfImage();
                image.Png = png;
                image.Width = width;
                image.Height = height;
                image.Name = name;
                map[name] = image;

                i = start + dataLen;
            }

            return map;
        }

        // Имя файла рисунка стоит перед его данными: u32 длина + UTF-16 строка.
        static string ReadName(byte[] body, int end)
        {
            for (int len = 8; len <= 260; len++)
            {
                int start = end - 2 * len;

                if (start < 4)
                {
                    break;
                }

                if (U32(body, start - 4) != len)
                {
                    continue;
                }

                string name = Encoding.Unicode.GetString(body, start, 2 * len);

                if (ImageName.IsMatch(name))
                {
                    return name;
                }
            }

            return null;
        }

        // Ссылки на рисунки сразу после вопроса: u32 длина + имя "{GUID}.png".
        static List<string> ReadRefs(byte[] body, int from, int to)
        {
            List<string> result = new List<string>();

            if (to > body.Length)
            {
                to = body.Length;
            }

            for (int pos = from; pos + 8 <= to; pos++)
            {
                int len = U32(body, pos);

                if (len < 8 || len > 260)
                {
                    continue;
                }

                int end = pos + 4 + 2 * len;

                if (end > to)
                {
                    continue;
                }

                string name = Encoding.Unicode.GetString(body, pos + 4, 2 * len);

                if (ImageName.IsMatch(name))
                {
                    result.Add(name);
                    pos = end - 1;
                }
            }

            return result;
        }

        static List<Blob> ReadBlobs(byte[] body)
        {
            List<Blob> list = new List<Blob>();
            int i = 0;
            int n = body.Length;

            while (true)
            {
                int j = Find(body, RtfMark, i, n);

                if (j < 0)
                {
                    break;
                }

                i = j + 2;

                if (j < 9)
                {
                    continue;
                }

                int ln = U32(body, j - 4);

                if (ln <= 0 || ln > 4000000)
                {
                    continue;
                }

                long endL = (long)j + 2L * ln;

                if (endL > n)
                {
                    continue;
                }

                int end = (int)endL;
                string rtf = Encoding.Unicode.GetString(body, j, end - j);
                MtfContent content = RtfParser.Parse(rtf);

                if (content.IsEmpty)
                {
                    continue;
                }

                Blob blob = new Blob();
                blob.Off = j;
                blob.End = end;
                blob.Pre = U32(body, j - 8);
                blob.Type = body[j - 9];
                blob.Content = content;
                list.Add(blob);
            }

            return list;
        }

        static List<RawQuestion> GroupQuestions(List<Blob> blobs, byte[] body)
        {
            List<RawQuestion> result = new List<RawQuestion>();
            RawQuestion cur = null;
            int prevEnd = 0;

            foreach (Blob b in blobs)
            {
                int gap = (b.Off - 4) - prevEnd;
                prevEnd = b.End;

                if (gap >= GAP_MIN && b.Pre == 5)
                {
                    if (result.Count > 0)
                    {
                        result[result.Count - 1].NextOff = b.Off;
                    }

                    cur = new RawQuestion();
                    cur.Type = b.Type;
                    cur.Content = b.Content;
                    cur.TextEnd = b.End;
                    cur.LastEnd = b.End;
                    cur.NextOff = body.Length;
                    result.Add(cur);
                }
                else if (cur != null)
                {
                    Item item = new Item();
                    item.Content = b.Content;
                    item.Marked = gap >= GAP_MIN && b.Pre == 10;
                    item.Off = b.Off;
                    item.End = b.End;
                    cur.Items.Add(item);
                    cur.LastEnd = b.End;
                }
            }

            return result;
        }

        static void FinishQuestion(RawQuestion q, byte[] body, Dictionary<string, MtfImage> images)
        {
            // Рисунки вопроса.
            int refEnd = Math.Min(q.NextOff, q.TextEnd + REF_WINDOW);

            foreach (string name in ReadRefs(body, q.TextEnd, refEnd))
            {
                MtfImage image;

                if (images.TryGetValue(name, out image))
                {
                    q.Figures.Add(image);
                }
            }

            switch (q.Type)
            {
                case 3:
                    foreach (Item it in q.Items)
                    {
                        q.Order.Add(it.Content);
                    }
                    break;

                case 4:
                    List<int> marked = new List<int>();

                    for (int i = 0; i < q.Items.Count; i++)
                    {
                        if (q.Items[i].Marked)
                        {
                            marked.Add(i);
                        }
                    }

                    int split = marked.Count >= 2 ? marked[1] : -1;

                    if (split > 0)
                    {
                        List<Item> left = q.Items.GetRange(0, split);
                        List<Item> right = q.Items.GetRange(split, q.Items.Count - split);
                        int[] perm = ReadPerm(body, left[left.Count - 1].End, right[0].Off - 4,
                                              left.Count, right.Count);

                        for (int i = 0; i < left.Count; i++)
                        {
                            int ri = (perm != null ? perm[i] : i + 1) - 1;

                            if (ri >= 0 && ri < right.Count)
                            {
                                MtfPair pair = new MtfPair();
                                pair.Left = left[i].Content;
                                pair.Right = right[ri].Content;
                                q.Pairs.Add(pair);
                            }
                        }
                    }
                    break;

                case 6:
                    q.NumericAnswer = ReadNumeric(body, q.TextEnd, q.NextOff);
                    break;

                case 8:
                    q.Mark = ReadPolygon(body, q.LastEnd, q.NextOff);
                    break;

                case 7:
                    ReadOpenAnswers(body, q.TextEnd, q.NextOff, q.OpenAnswers);
                    break;

                default:
                    int n = q.Items.Count;
                    bool[] flags = ReadFlags(body, q.LastEnd,
                        Math.Min(q.NextOff, q.LastEnd + 512), n);

                    if (flags == null)
                    {
                        flags = new bool[n];

                        for (int i = 0; i < n; i++)
                        {
                            flags[i] = q.Items[i].Marked;
                        }
                    }

                    for (int i = 0; i < n; i++)
                    {
                        MtfAnswer a = new MtfAnswer();
                        a.Content = q.Items[i].Content;
                        a.Correct = flags[i];
                        q.Answers.Add(a);
                    }
                    break;
            }
        }

        // Числовой ответ: после текста вопроса идёт блок 01 01 00 00 + double.
        static string ReadNumeric(byte[] body, int from, int to)
        {
            int limit = Math.Min(body.Length - 10, Math.Min(to, from + 240));

            for (int i = from; i <= limit; i++)
            {
                if (body[i] == 0x01 && body[i + 1] == 0x01)
                {
                    // После двух байтов 01 01 сразу идёт double с ответом.
                    double value = BitConverter.ToDouble(body, i + 2);

                    if (!double.IsNaN(value) && !double.IsInfinity(value) &&
                        value > -1000000 && value < 1000000)
                    {
                        return FormatNumber(value);
                    }
                }
            }

            return null;
        }

        static string FormatNumber(double value)
        {
            if (Math.Abs(value - Math.Round(value)) < 0.000001)
            {
                return Math.Round(value).ToString("0", CultureInfo.InvariantCulture);
            }

            return value.ToString("0.####", CultureInfo.InvariantCulture);
        }

        // Эталонный ответ открытого задания: 01 + u32 длина + UTF-16 текст + нули.
        static void ReadOpenAnswers(byte[] body, int from, int to, List<string> result)
        {
            int limit = Math.Min(body.Length, Math.Min(to, from + 320));

            for (int pos = from; pos + 5 <= limit; pos += 2)
            {
                if (body[pos] != 0x01)
                {
                    continue;
                }

                int len = U32(body, pos + 1);

                if (len < 1 || len > 100)
                {
                    continue;
                }

                int start = pos + 5;
                int end = start + 2 * len;

                if (end + 4 > body.Length || end > limit)
                {
                    continue;
                }

                if (body[end] != 0 || body[end + 1] != 0 ||
                    body[end + 2] != 0 || body[end + 3] != 0)
                {
                    continue;
                }

                string text = Encoding.Unicode.GetString(body, start, 2 * len);

                if (!IsAnswerText(text))
                {
                    continue;
                }

                if (!result.Contains(text))
                {
                    result.Add(text);
                }

                pos = end + 3;
            }
        }

        static bool IsAnswerText(string text)
        {
            bool hasLetter = false;

            foreach (char c in text)
            {
                if (char.IsLetter(c))
                {
                    hasLetter = true;
                    continue;
                }

                if (char.IsWhiteSpace(c) || char.IsDigit(c) ||
                    c == '-' || c == '+' || c == '.' || c == ',' || c == '(' || c == ')')
                {
                    continue;
                }

                return false;
            }

            return hasLetter;
        }

        // Массив правильности: после маркера 0a 00 00 00 идёт по u32 на ответ.
        static bool[] ReadFlags(byte[] body, int from, int to, int n)
        {
            int pos = from;

            while (true)
            {
                int m = Find(body, FlagMark, pos, to);

                if (m < 0)
                {
                    return null;
                }

                bool[] flags = new bool[n];
                bool ok = true;
                int correct = 0;

                for (int k = 0; k < n; k++)
                {
                    int v = U32(body, m + 4 + 4 * k);

                    if (v == 1)
                    {
                        flags[k] = true;
                        correct++;
                    }
                    else if (v == 0)
                    {
                        flags[k] = false;
                    }
                    else
                    {
                        ok = false;
                        break;
                    }
                }

                if (ok && correct >= 1)
                {
                    return flags;
                }

                pos = m + 4;
            }
        }

        // Перестановка для соответствия: n u32 (1-based индекс справа).
        static int[] ReadPerm(byte[] body, int from, int to, int n, int rightCount)
        {
            int pos = from;

            while (true)
            {
                int m = Find(body, FlagMark, pos, to);

                if (m < 0)
                {
                    return null;
                }

                int[] perm = new int[n];
                bool ok = true;
                HashSet<int> used = new HashSet<int>();

                for (int k = 0; k < n; k++)
                {
                    int v = U32(body, m + 4 + 4 * k);

                    if (v >= 1 && v <= rightCount)
                    {
                        perm[k] = v;
                        used.Add(v);
                    }
                    else
                    {
                        ok = false;
                        break;
                    }
                }

                if (ok && used.Count == n)
                {
                    return perm;
                }

                pos = m + 4;
            }
        }

        // Область для вопроса «метка на изображении».
        static int[] ReadPolygon(byte[] body, int lastEnd, int nextOff)
        {
            for (int c = 1; c <= 16; c++)
            {
                int cp = nextOff - 18 - 8 * c;

                if (cp < lastEnd || cp < 0)
                {
                    break;
                }

                if (U32(body, cp) != c)
                {
                    continue;
                }

                List<int> xs = new List<int>();
                List<int> ys = new List<int>();
                bool ok = true;

                for (int k = 0; k < c; k++)
                {
                    int xx = U32(body, cp + 4 + 8 * k);
                    int yy = U32(body, cp + 8 + 8 * k);

                    if (xx < 0 || xx > 5000 || yy < 0 || yy > 5000)
                    {
                        ok = false;
                        break;
                    }

                    xs.Add(xx);
                    ys.Add(yy);
                }

                if (ok && xs.Count > 0)
                {
                    int x0 = int.MaxValue, y0 = int.MaxValue;
                    int x1 = int.MinValue, y1 = int.MinValue;

                    for (int k = 0; k < xs.Count; k++)
                    {
                        if (xs[k] < x0) x0 = xs[k];
                        if (ys[k] < y0) y0 = ys[k];
                        if (xs[k] > x1) x1 = xs[k];
                        if (ys[k] > y1) y1 = ys[k];
                    }

                    if (x1 > x0)
                    {
                        return new[] { x0, y0, x1, y1 };
                    }
                }
            }

            return null;
        }

        static bool IsUsable(RawQuestion q)
        {
            switch (q.Type)
            {
                case 3:
                    return q.Order.Count >= 2;

                case 4:
                    if (q.Pairs.Count < 2)
                    {
                        return false;
                    }

                    foreach (MtfPair p in q.Pairs)
                    {
                        if (p.Right == null || p.Right.IsEmpty)
                        {
                            return false;
                        }
                    }

                    return true;

                case 6:
                    return q.Content.PlainText.Length > 0;

                case 7:
                    return q.Content.PlainText.Length > 0;

                case 8:
                    return true;

                default:
                    if (q.Answers.Count < 1)
                    {
                        return false;
                    }

                    foreach (MtfAnswer a in q.Answers)
                    {
                        if (a.Correct)
                        {
                            return true;
                        }
                    }

                    return false;
            }
        }

        static int Find(byte[] data, byte[] pattern, int start, int end)
        {
            if (start < 0)
            {
                start = 0;
            }

            if (end > data.Length)
            {
                end = data.Length;
            }

            int last = end - pattern.Length;

            for (int i = start; i <= last; i++)
            {
                bool ok = true;

                for (int j = 0; j < pattern.Length; j++)
                {
                    if (data[i + j] != pattern[j])
                    {
                        ok = false;
                        break;
                    }
                }

                if (ok)
                {
                    return i;
                }
            }

            return -1;
        }

        static int BigEndian(byte[] data, int offset)
        {
            return (data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3];
        }

        static int U32(byte[] b, int o)
        {
            if (o < 0 || o + 4 > b.Length)
            {
                return -1;
            }

            return b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24);
        }
    }
}
