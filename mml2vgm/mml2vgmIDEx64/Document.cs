using Corex64;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace mml2vgmIDEx64
{
    public class Document
    {
        public enum EnmCompileStatus
        {
            None,
            NeedCompile,
            Compiling,
            Success,
            Failed,
            ReqCompile
        }

        public string gwiFullPath = "";
        public string parentFullPath = "";
        public msgInfo[] errBox = null;
        public msgInfo[] wrnBox = null;
        public TreeNode gwiTree = null;
        public FrmEditor editor = null;
        public Tuple<string,string>[] tag= null;

        public bool isNew = false;
        public bool edit = false;
        public bool isMp3 = false;

        public EnmCompileStatus compileStatus = EnmCompileStatus.None;
        public EnmMmlFileFormat srcFileFormat = EnmMmlFileFormat.unknown;
        public EnmFileFormat dstFileFormat = EnmFileFormat.unknown;
        public object compiledData = null;

        public Document(Setting setting, EnmMmlFileFormat fmt, bool loadTemplate = true)//,FrmSien sien)
        {
            gwiFullPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "(新規mmlファイル).gwi");
            errBox = null;
            wrnBox = null;
            InitFolderTree();
            editor = new FrmEditor(setting, fmt);//, sien);
            editor.Text = Path.GetFileName(gwiFullPath + "*");
            if (loadTemplate)
            {
                string filename = Path.Combine(System.Windows.Forms.Application.StartupPath, "Template.gwi");
                try { SetEditorText(File.ReadAllText(filename)); } catch {; }
            }
            editor.Tag = this;
            editor.azukiControl.Tag = this;
            isNew = true;
            edit = false;
            compileStatus = EnmCompileStatus.None;
            srcFileFormat = fmt;
            dstFileFormat = EnmFileFormat.unknown;
            compiledData = null;
        }

        public bool InitOpen(string fullPath)
        {
            fullPath = fullPath.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);

            if (!File.Exists(fullPath))
            {
                return false;
            }

            EnmMmlFileFormat fmt = Common.GetEnmMmlFileFormat(Path.GetExtension(fullPath));
            string txt = ReadTextFile(fullPath, fmt);
            bool enterCodeChanged = false;
            if (editor.setting != null && editor.setting.other.ChangeEnterCode)
            {
                int len = txt.Length;
                txt = ChangeEnterCode(txt);
                enterCodeChanged = len != txt.Length;
            }

            return InitOpenText(fullPath, txt, fmt, enterCodeChanged);
        }

        /// <summary>
        /// Applies already-read text to a newly created document. The caller
        /// can perform file I/O and newline normalization off the UI thread.
        /// </summary>
        public bool InitOpenText(string fullPath, string txt, EnmMmlFileFormat fmt, bool enterCodeChanged)
        {
            fullPath = fullPath.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
            if (txt == null) txt = "";

            gwiFullPath = fullPath;
            errBox = null;
            wrnBox = null;
            InitFolderTree();
            editor.Text = Path.GetFileName(fullPath);
            srcFileFormat = fmt;

            edit = false;
            if (enterCodeChanged)
            {
                edit = true;
                editor.Text = Path.GetFileName(gwiFullPath + "*");
            }

            SetEditorText(txt);
            editor.RequestViewportHighlight();
            editor.Tag = this;
            editor.azukiControl.Tag = this;
            isNew = false;

            compileStatus = EnmCompileStatus.NeedCompile;
            dstFileFormat = EnmFileFormat.unknown;
            compiledData = null;

            return true;
        }

        private static void SetEditorText(FrmEditor editor, string txt)
        {
            editor.azukiControl.IsRecordingHistory = false;
            try
            {
                editor.azukiControl.Text = txt ?? "";
            }
            finally
            {
                editor.azukiControl.IsRecordingHistory = true;
            }
            editor.azukiControl.ClearHistory();
        }

        private void SetEditorText(string txt)
        {
            SetEditorText(editor, txt);
        }

        /// <summary>
        /// Reads a source file using the encoding the editor expects. Safe to
        /// call from a background thread.
        /// </summary>
        public static string ReadTextFile(string fullPath, EnmMmlFileFormat fmt)
        {
            switch (fmt)
            {
                case EnmMmlFileFormat.MUC:
                case EnmMmlFileFormat.MML:
                case EnmMmlFileFormat.MDL:
                case EnmMmlFileFormat.MUS:
                    return File.ReadAllText(fullPath, Encoding.GetEncoding(932));
                case EnmMmlFileFormat.SION:
                    return SionMml.ReadText(fullPath);
                default:
                    return File.ReadAllText(fullPath);
            }
        }

        /// <summary>
        /// Normalizes line endings to CRLF. Returns the original string when
        /// no change is needed, avoiding a full duplicate for normal files.
        /// </summary>
        public static string ChangeEnterCode(string txt)
        {
            if (string.IsNullOrEmpty(txt)) return txt;

            bool needsChange = false;
            for (int i = 0; i < txt.Length; i++)
            {
                char c = txt[i];
                if (c == '\n' && (i == 0 || txt[i - 1] != '\r'))
                {
                    needsChange = true;
                    break;
                }
                if (c == '\r' && (i + 1 >= txt.Length || txt[i + 1] != '\n'))
                {
                    needsChange = true;
                    break;
                }
            }
            if (!needsChange) return txt;

            StringBuilder buf = new StringBuilder(txt.Length + 16);
            for (int i = 0; i < txt.Length; i++)
            {
                char c = txt[i];
                if (c == '\r')
                {
                    buf.Append("\r\n");
                    if (i + 1 < txt.Length && txt[i + 1] == '\n') i++;
                }
                else if (c == '\n')
                {
                    buf.Append("\r\n");
                }
                else
                {
                    buf.Append(c);
                }
            }
            return buf.ToString();
        }

        public bool InitOpen(string fullPath,string[] buf,EnmMmlFileFormat srcFileFormat)
        {
            fullPath = fullPath.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);

            if (buf==null || buf.Length<1)
            {
                return false;
            }

            gwiFullPath = fullPath;
            errBox = null;
            wrnBox = null;
            InitFolderTree();
            editor.Text = Path.GetFileName(fullPath);
            this.srcFileFormat = srcFileFormat;
            SetEditorText(string.Join("\r\n", buf));
            editor.Tag = this;
            editor.azukiControl.Tag = this;
            isNew = false;
            edit = false;

            compileStatus = EnmCompileStatus.NeedCompile;
            dstFileFormat = EnmFileFormat.unknown;
            compiledData = null;
            return true;
        }

        public bool InitOpen(string fullPath, string context)
        {
            fullPath = fullPath.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);

            gwiFullPath = fullPath;
            errBox = null;
            wrnBox = null;
            InitFolderTree();
            editor.Text = Path.GetFileName(fullPath);
            SetEditorText(context);
            editor.Tag = this;
            editor.azukiControl.Tag = this;
            isNew = true;
            edit = true;

            return true;
        }

        private void InitFolderTree()
        {
            string path1 = Path.GetDirectoryName(gwiFullPath);
            path1 = string.IsNullOrEmpty(path1) ? gwiFullPath : path1;
            TreeNode tn = new TreeNode(path1, 1, 1);
            gwiTree = tn;
            // Populate lazily when the folder tree is actually shown/expanded.
            tn.Nodes.Add("!dmy");

        }
    }

}
