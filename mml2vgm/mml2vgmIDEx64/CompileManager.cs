using Corex64;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;

namespace mml2vgmIDEx64
{
    public class CompileManager
    {
        public enum enmCompileCommand
        {
            compile, play
        }

        public class queItem
        {
            public enmCompileCommand cmd;
            public Document doc;
            public string srcText;
            public object param;
            //private enmCompileCommand compile;
            public Action<queItem> callPlayBack;

            public queItem(enmCompileCommand compile, Document doc, string srcText, Action<queItem> callPlayBack = null, object param = null)
            {
                this.cmd = compile;
                this.doc = doc;
                this.srcText = srcText;
                this.callPlayBack = callPlayBack;
                this.param = param;
            }
        }

        private Queue<queItem> queCompile = new Queue<queItem>();
        private object lockobj = new object();
        private Thread _runner = null;
        public Thread runner
        {
            get
            {
                lock (lockobj) return _runner;
            }
            set
            {
                lock (lockobj) _runner = value;
            }
        }
        private Action<string> disp = null;
        private mucomManager mucom = null;
        private PMDManager pmd = null;
        private MoonDriverManager moonDriver = null;
        private MuapManager muap = null;

        public CompileManager(Action<string> disp, mucomManager mucom,PMDManager pmd, MoonDriverManager moonDriver, MuapManager muap)
        {
            this.disp = disp;
            this.mucom = mucom;
            this.pmd = pmd;
            this.moonDriver = moonDriver;
            this.muap = muap;
        }

        public void RequestCompile(Document doc, string srcText,object param=null)
        {
            if (doc == null) return;
            if (doc.compileStatus == Document.EnmCompileStatus.Compiling) return;

            doc.compileStatus = Document.EnmCompileStatus.ReqCompile;
            queCompile.Enqueue(new queItem(enmCompileCommand.compile, doc, srcText, null, param));

            KickRunner();
        }

        public void RequestPlayBack(Document doc, Action<queItem> callPlayBack)
        {
            if (doc == null) return;
            queCompile.Enqueue(new queItem(enmCompileCommand.play, doc, null, callPlayBack, null));

            KickRunner();
        }


        private void KickRunner()
        {
            if (runner != null) return;

            runner = new Thread(run);
            runner.Start();
        }

        private void run()
        {
            while (queCompile.Count > 0)
            {
                queItem qi = queCompile.Dequeue();

                switch (qi.cmd)
                {
                    case enmCompileCommand.compile:
                        if (qi.doc == null) break;
                        if (qi.srcText == null)
                        {
                            qi.doc.compileStatus = Document.EnmCompileStatus.Success;//対象がない場合は無条件で成功
                            break;
                        }
                        Compile(qi);
                        break;
                    case enmCompileCommand.play:
                        if (qi.doc == null) break;
                        if (qi.doc.compileStatus != Document.EnmCompileStatus.Success) break;
                        qi.callPlayBack?.Invoke(qi);
                        break;
                }
            }

            runner = null;
        }



        private void Compile(queItem qi)
        {

            string ext = Path.GetExtension(qi.doc.gwiFullPath).ToLower();
            switch (ext)
            {
                case ".gwi":
                    Compile_GWI(qi);
                    break;
                case ".muc":
                    Compile_MUC(qi);
                    break;
                case ".mml":
                    Compile_MML(qi);
                    break;
                case ".mdl":
                    Compile_MDL(qi);
                    break;
                case ".mus":
                    Compile_MUS(qi);
                    break;
                case ".sionmml":
                case ".sion":
                    Compile_SION(qi);
                    break;
            }

        }

        private void Compile_SION(queItem qi)
        {
            msgBox.clear();

            string[] messages = null;
            int[] positions = null;
            bool isSuccess = true;
            try
            {
                using (SionEngine engine = new SionEngine())
                {
                    isSuccess = engine.Compile(qi.srcText == null ? "" : qi.srcText);
                    messages = engine.GetMessages();
                    positions = engine.GetMessagePositions();
                }
            }
            catch
            {
                isSuccess = false;
            }

            qi.doc.compiledData = qi.srcText;
            qi.doc.compileStatus = isSuccess ? Document.EnmCompileStatus.Success : Document.EnmCompileStatus.Failed;
            qi.doc.dstFileFormat = EnmFileFormat.SION;

            List<msgInfo> errs = new List<msgInfo>();
            List<msgInfo> wrns = new List<msgInfo>();
            if (messages != null)
            {
                for (int msgIndex = 0; msgIndex < messages.Length; msgIndex++)
                {
                    string message = messages[msgIndex];
                    if (string.IsNullOrEmpty(message)) continue;
                    int srcLine = positions != null && msgIndex < positions.Length
                        ? SionLineFromOffset(qi.srcText, positions[msgIndex]) : -1;
                    string[] lines = message.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');
                    foreach (string raw in lines)
                    {
                        string line = raw.Trim();
                        if (line.Length == 0 || line.StartsWith("  at:")) continue;
                        bool warning = line.StartsWith("WARNING:");
                        if (!warning && !line.StartsWith("ERROR:")) continue;
                        string body = line.Substring(line.IndexOf(':') + 1).Trim();
                        msgInfo mi = new msgInfo(null, "", srcLine, -1, 0, body);
                        if (warning) wrns.Add(mi); else errs.Add(mi);
                    }
                }
            }

            qi.doc.errBox = errs.ToArray();
            qi.doc.wrnBox = wrns.ToArray();
        }

        private static int SionLineFromOffset(string text, int pos)
        {
            if (text == null || pos < 0) return -1;
            if (pos > text.Length) pos = text.Length;
            int line = 1;
            for (int i = 0; i < pos; i++)
                if (text[i] == '\n') line++;
            return line;
        }

        private void Compile_MDL(queItem qi)
        {
            if (moonDriver == null)
            {
                qi.doc.compileStatus = Document.EnmCompileStatus.Success;
                return;
            }

            string tempPath = Path.Combine(Common.GetApplicationDataFolder(true), "temp", Path.GetFileName(qi.doc.gwiFullPath));
            string path1 = Path.GetDirectoryName(qi.doc.gwiFullPath);
            path1 = string.IsNullOrEmpty(path1) ? qi.doc.gwiFullPath : path1;
            string wrkPath = path1;
            msgBox.clear();
            musicDriverInterface.MmlDatum[] mData = null;
            bool isSuccess = true;

            try
            {
                mData = moonDriver.compileFromSrcText(qi.srcText, wrkPath, qi.param.ToString(), Point.Empty, true);
            }
            catch
            {
                isSuccess = false;
            }
            if (mData == null) isSuccess = false;

            qi.doc.compiledData = mData;
            qi.doc.compileStatus = isSuccess ? Document.EnmCompileStatus.Success : Document.EnmCompileStatus.Failed;
            qi.doc.dstFileFormat = EnmFileFormat.MDR;

            musicDriverInterface.CompilerInfo ci = moonDriver.GetCompilerInfo();

            List<msgInfo> lstMsgInfo = new List<msgInfo>();
            if (ci != null && ci.errorList != null)
            {
                foreach (Tuple<int, int, string> mes in ci.errorList)
                {
                    msgInfo mi = new msgInfo(null,"", mes.Item1, mes.Item2, 0, mes.Item3);
                    lstMsgInfo.Add(mi);
                }
            }
            qi.doc.errBox = lstMsgInfo.ToArray();

            lstMsgInfo.Clear();
            if (ci != null && ci.warningList != null)
            {
                foreach (Tuple<int, int, string> mes in ci.warningList)
                {
                    msgInfo mi = new msgInfo(null,"", mes.Item1, mes.Item2, 0, mes.Item3);
                    lstMsgInfo.Add(mi);
                }
            }
            qi.doc.wrnBox = lstMsgInfo.ToArray();

        }

        private void Compile_MML(queItem qi)
        {
            if (pmd == null)
            {
                qi.doc.compileStatus = Document.EnmCompileStatus.Success;
                return;
            }

            string tempPath = Path.Combine(Common.GetApplicationDataFolder(true), "temp", Path.GetFileName(qi.doc.gwiFullPath));
            string path1 = Path.GetDirectoryName(qi.doc.gwiFullPath);
            path1 = string.IsNullOrEmpty(path1) ? qi.doc.gwiFullPath : path1;
            string wrkPath = path1;
            msgBox.clear();
            musicDriverInterface.MmlDatum[] mData = null;
            bool isSuccess = true;

            try
            {
                mData = pmd.compileFromSrcText(qi.srcText, wrkPath, qi.param.ToString(), Point.Empty, true);
            }
            catch
            {
                isSuccess = false;
            }
            if (mData == null) isSuccess = false;

            qi.doc.compiledData = mData;
            qi.doc.compileStatus = isSuccess ? Document.EnmCompileStatus.Success : Document.EnmCompileStatus.Failed;
            qi.doc.dstFileFormat = EnmFileFormat.M;

            musicDriverInterface.CompilerInfo ci = pmd.GetCompilerInfo();

            List<msgInfo> lstMsgInfo = new List<msgInfo>();
            if (ci != null && ci.errorList != null)
            {
                foreach (Tuple<int, int, string> mes in ci.errorList)
                {
                    msgInfo mi = new msgInfo(null,"", mes.Item1, mes.Item2, 0, mes.Item3);
                    lstMsgInfo.Add(mi);
                }
            }
            qi.doc.errBox = lstMsgInfo.ToArray();

            lstMsgInfo.Clear();
            if (ci != null && ci.warningList != null)
            {
                foreach (Tuple<int, int, string> mes in ci.warningList)
                {
                    msgInfo mi = new msgInfo(null,"", mes.Item1, mes.Item2, 0, mes.Item3);
                    lstMsgInfo.Add(mi);
                }
            }
            qi.doc.wrnBox = lstMsgInfo.ToArray();

        }

        private void Compile_MUC(queItem qi)
        {
            if (mucom == null)
            {
                qi.doc.compileStatus = Document.EnmCompileStatus.Success;
                return;
            }

            string tempPath = Path.Combine(Common.GetApplicationDataFolder(true), "temp", Path.GetFileName(qi.doc.gwiFullPath));
            string path1 = Path.GetDirectoryName(qi.doc.gwiFullPath);
            path1 = string.IsNullOrEmpty(path1) ? qi.doc.gwiFullPath : path1;
            string wrkPath = path1;
            msgBox.clear();
            musicDriverInterface.MmlDatum[] mubData = null;
            bool isSuccess = true;

            try
            {
                mubData = mucom.compileFromSrcText(qi.srcText, wrkPath, Point.Empty);
            }
            catch
            {
                isSuccess = false;
            }
            if (mubData == null) isSuccess = false;

            qi.doc.compiledData = mubData;
            qi.doc.compileStatus = isSuccess ? Document.EnmCompileStatus.Success : Document.EnmCompileStatus.Failed;
            qi.doc.dstFileFormat = EnmFileFormat.MUB;

            musicDriverInterface.CompilerInfo ci = mucom.GetCompilerInfo();

            List<msgInfo> lstMsgInfo = new List<msgInfo>();
            if (ci != null && ci.errorList != null)
            {
                foreach (Tuple<int, int, string> mes in ci.errorList)
                {
                    msgInfo mi = new msgInfo(null,"", mes.Item1, mes.Item2, 0, mes.Item3);
                    lstMsgInfo.Add(mi);
                }
            }
            qi.doc.errBox = lstMsgInfo.ToArray();

            lstMsgInfo.Clear();
            if (ci != null && ci.warningList != null)
            {
                foreach (Tuple<int, int, string> mes in ci.warningList)
                {
                    msgInfo mi = new msgInfo(null,"", mes.Item1, mes.Item2, 0, mes.Item3);
                    lstMsgInfo.Add(mi);
                }
            }
            qi.doc.wrnBox = lstMsgInfo.ToArray();

            Tuple<string,string>[] mucomTag = mucom.GetTagFromBuf(mubData, new myEncoding());
            qi.doc.tag = mucomTag;

        }

        private void Compile_GWI(queItem qi)
        {
            object compileTargetDocument = qi.doc;
            string stPath = System.Windows.Forms.Application.StartupPath;
            string[] activeMMLTextLines = qi.srcText.Split(new string[] { "\r\n" }, StringSplitOptions.None);
            string tempPath = Path.Combine(Common.GetApplicationDataFolder(true), "temp", Path.GetFileName(qi.doc.gwiFullPath));
            string path1 = Path.GetDirectoryName(qi.doc.gwiFullPath);
            path1 = string.IsNullOrEmpty(path1) ? qi.doc.gwiFullPath : path1;
            string wrkPath = path1;
            msgBox.clear();

            Mml2vgm mv = new Mml2vgm(compileTargetDocument, activeMMLTextLines, tempPath, null, stPath, disp, wrkPath, false);
            mv.isIDE = true;
            int result;
            try
            {
                result = mv.Start();
            }
            catch (Exception ex)
            {
                msgBox.setErrMsg(new msgInfo(null, "", -1, -1, -1, ex.Message));
                qi.doc.errBox = msgBox.getErr();
                qi.doc.wrnBox = msgBox.getWrn();
                qi.doc.dstFileFormat = EnmFileFormat.unknown;
                qi.doc.compiledData = null;
                qi.doc.compileStatus = Document.EnmCompileStatus.Failed;
                disp(ex.ToString());
                return;
            }

            qi.doc.errBox = msgBox.getErr();
            qi.doc.wrnBox = msgBox.getWrn();

            disp("\r\n");
            disp(string.Format(Msg.get("I0110"), msgBox.getErr().Length, msgBox.getWrn().Length));
            if (result == 0 && mv.desVGM != null)
            {
                if (mv.desVGM.loopSamples != -1)
                {
                    disp(string.Format(Msg.get("I0111"), mv.desVGM.loopClock));
                    if (mv.desVGM.info.format == enmFormat.VGM)
                        disp(string.Format(Msg.get("I0112"), mv.desVGM.loopSamples, mv.desVGM.loopSamples / 44100L));
                    else
                        disp(string.Format(Msg.get("I0112"), mv.desVGM.loopSamples, mv.desVGM.loopSamples / (mv.desVGM.info.xgmSamplesPerSecond)));
                }
                disp(string.Format(Msg.get("I0113"), mv.desVGM.lClock));
                if (mv.desVGM.info.format == enmFormat.VGM)
                    disp(string.Format(Msg.get("I0114"), mv.desVGM.dSample, mv.desVGM.dSample / 44100L));
                else
                    disp(string.Format(Msg.get("I0114"), mv.desVGM.dSample, mv.desVGM.dSample / (mv.desVGM.info.xgmSamplesPerSecond)));
            }
            disp(Msg.get("I0126"));

            if (result == 0 && mv.desVGM != null && mv.desBuf != null)
            {
                if (mv.desVGM.info.format == enmFormat.VGM)
                {
                    uint EOFOffset = Common.getLE32(mv.desBuf, 0x04) + (uint)mv.desVGM.dummyCmdCounter;
                    Common.SetLE32(mv.desBuf, 0x04, EOFOffset);

                    uint GD3Offset = Common.getLE32(mv.desBuf, 0x14) + (uint)mv.desVGM.dummyCmdCounter;
                    Common.SetLE32(mv.desBuf, 0x14, GD3Offset);

                    uint LoopOffset = (uint)mv.desVGM.dummyCmdLoopOffset - 0x1c;
                    Common.SetLE32(mv.desBuf, 0x1c, LoopOffset);
                }

                qi.doc.dstFileFormat = mv.desVGM.info.format == enmFormat.VGM
                    ? EnmFileFormat.VGM
                    : (mv.desVGM.info.format == enmFormat.XGM
                    ? EnmFileFormat.XGM
                    : EnmFileFormat.ZGM);
                qi.doc.compiledData = mv;
                qi.doc.compileStatus = Document.EnmCompileStatus.Success;
            }
            else
            {
                if (result == 0 && mv.desVGM == null)
                {
                    msgBox.setErrMsg(new msgInfo(null, "", -1, -1, -1, "Compiler returned no output data."));
                    qi.doc.errBox = msgBox.getErr();
                }
                qi.doc.dstFileFormat = EnmFileFormat.unknown;
                qi.doc.compiledData = null;
                qi.doc.compileStatus = Document.EnmCompileStatus.Failed;
            }

        }

        private void Compile_MUS(queItem qi)
        {
            if (muap == null)
            {
                qi.doc.compileStatus = Document.EnmCompileStatus.Success;
                return;
            }

            //string tempPath = Path.Combine(Common.GetApplicationDataFolder(true), "temp", Path.GetFileName(qi.doc.gwiFullPath));
            //string path1 = Path.GetDirectoryName(qi.doc.gwiFullPath);
            //path1 = string.IsNullOrEmpty(path1) ? qi.doc.gwiFullPath : path1;
            //string wrkPath = path1;
            //msgBox.clear();
            //musicDriverInterface.MmlDatum[] mubData = null;
            //bool isSuccess = true;

            //try
            //{
            //    mubData = muap.compileFromSrcText(qi.srcText, wrkPath, Point.Empty);
            //}
            //catch
            //{
            //    isSuccess = false;
            //}
            //if (mubData == null) isSuccess = false;

            //qi.doc.compiledData = mubData;
            //qi.doc.compileStatus = isSuccess ? Document.EnmCompileStatus.Success : Document.EnmCompileStatus.Failed;
            //qi.doc.dstFileFormat = EnmFileFormat.MUB;

            //musicDriverInterface.CompilerInfo ci = mucom.GetCompilerInfo();

            //List<msgInfo> lstMsgInfo = new List<msgInfo>();
            //if (ci != null && ci.errorList != null)
            //{
            //    foreach (Tuple<int, int, string> mes in ci.errorList)
            //    {
            //        msgInfo mi = new msgInfo(null, "", mes.Item1, mes.Item2, 0, mes.Item3);
            //        lstMsgInfo.Add(mi);
            //    }
            //}
            //qi.doc.errBox = lstMsgInfo.ToArray();

            //lstMsgInfo.Clear();
            //if (ci != null && ci.warningList != null)
            //{
            //    foreach (Tuple<int, int, string> mes in ci.warningList)
            //    {
            //        msgInfo mi = new msgInfo(null, "", mes.Item1, mes.Item2, 0, mes.Item3);
            //        lstMsgInfo.Add(mi);
            //    }
            //}
            //qi.doc.wrnBox = lstMsgInfo.ToArray();

            //Tuple<string, string>[] mucomTag = mucom.GetTagFromBuf(mubData, new myEncoding());
            //qi.doc.tag = mucomTag;

        }

    }
}
