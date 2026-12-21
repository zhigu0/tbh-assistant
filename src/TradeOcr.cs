using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using Windows.Foundation;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Windows.Storage.Streams;

// 贸易船倒计时读取：使用 Windows 自带 OCR（WinRT），优先英文识别器。
// 只读；不接触游戏内存。OCR 不可用时返回空串，由调用方记录诊断并终止自动流程。
public static class TradeOcr
{
    private static readonly object Sync = new object();
    private static OcrEngine _engine;
    private static bool _initTried;
    private static string _diag = "";

    public static string Diagnostic
    {
        get { lock (Sync) return _diag; }
    }

    public static string ReadText(Bitmap crop)
    {
        if (crop == null) return "";
        lock (Sync)
        {
            EnsureEngine();
            if (_engine == null) return "";
            string tmp = Path.Combine(Path.GetTempPath(),
                "tbh_trade_ocr_" + System.Diagnostics.Process.GetCurrentProcess().Id + ".png");
            try
            {
                crop.Save(tmp, ImageFormat.Png);
                StorageFile file = Wait(StorageFile.GetFileFromPathAsync(tmp));
                using (IRandomAccessStream stream = Wait(file.OpenAsync(FileAccessMode.Read)))
                {
                    BitmapDecoder decoder = Wait(BitmapDecoder.CreateAsync(stream));
                    using (SoftwareBitmap bmp = Wait(decoder.GetSoftwareBitmapAsync()))
                    {
                        OcrResult result = Wait(_engine.RecognizeAsync(bmp));
                        return result == null || result.Text == null ? "" : result.Text;
                    }
                }
            }
            catch (Exception ex)
            {
                _diag = "OCR失败: " + ex.Message;
                return "";
            }
            finally
            {
                try { File.Delete(tmp); } catch { }
            }
        }
    }

    private static void EnsureEngine()
    {
        if (_initTried) return;
        _initTried = true;
        try
        {
            // 英文识别器对数字最稳；没有英文语言包时退回用户配置语言。
            _engine = OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en-US"));
            if (_engine == null) _engine = OcrEngine.TryCreateFromUserProfileLanguages();
            if (_engine == null)
            {
                _diag = "Windows OCR 不可用（缺少识别语言包）";
                return;
            }
            string langs = "";
            foreach (Language l in OcrEngine.AvailableRecognizerLanguages) langs += (langs.Length > 0 ? "," : "") + l.LanguageTag;
            _diag = "OCR=" + _engine.RecognizerLanguage.LanguageTag + " available=" + langs;
        }
        catch (Exception ex)
        {
            _engine = null;
            _diag = "OCR初始化失败: " + ex.Message;
        }
    }

    private static T Wait<T>(IAsyncOperation<T> op)
    {
        IAsyncInfo info = (IAsyncInfo)op;
        DateTime end = DateTime.Now.AddSeconds(6);
        while (info.Status == AsyncStatus.Started && DateTime.Now < end)
            Thread.Sleep(20);
        if (info.Status != AsyncStatus.Completed)
            throw new Exception("winrt async status " + info.Status + " error " + info.ErrorCode);
        return op.GetResults();
    }
}
