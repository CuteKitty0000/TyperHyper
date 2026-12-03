using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace TyperHyper
{
    public class CapturedScreen : IDisposable
    {
        public string DataUri { get; set; }
        public byte[] ImageBytes { get; set; }
        public Bitmap PreviewBitmap { get; set; }
        public int OriginalWidth { get; set; }
        public int OriginalHeight { get; set; }
        public int EncodedWidth { get; set; }
        public int EncodedHeight { get; set; }
        public long PayloadBytes { get; set; }

        public void Dispose()
        {
            if (PreviewBitmap != null)
            {
                PreviewBitmap.Dispose();
                PreviewBitmap = null;
            }
        }
    }

    public static class ScreenCapture
    {
        public static CapturedScreen Capture(bool allMonitors, int maxWidth, int jpegQuality)
        {
            Rectangle bounds = allMonitors
                ? SystemInformation.VirtualScreen
                : Screen.PrimaryScreen.Bounds;

            using (Bitmap raw = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(raw))
                {
                    try
                    {
                        g.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size, CopyPixelOperation.SourceCopy);
                    }
                    catch (System.ComponentModel.Win32Exception wex)
                    {
                        throw new InvalidOperationException(
                            "Unable to read screen pixels (the desktop may be locked, asleep, or behind a UAC prompt): " + wex.Message,
                            wex);
                    }
                }

                int targetW = raw.Width;
                int targetH = raw.Height;
                if (maxWidth > 0 && raw.Width > maxWidth)
                {
                    double scale = (double)maxWidth / raw.Width;
                    targetW = maxWidth;
                    targetH = Math.Max(1, (int)Math.Round(raw.Height * scale));
                }

                Bitmap uploadBmp = raw;
                Bitmap resized = null;
                try
                {
                    if (targetW != raw.Width || targetH != raw.Height)
                    {
                        resized = new Bitmap(targetW, targetH, PixelFormat.Format24bppRgb);
                        using (Graphics g2 = Graphics.FromImage(resized))
                        {
                            g2.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            g2.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            g2.SmoothingMode = SmoothingMode.HighQuality;
                            g2.DrawImage(raw, 0, 0, targetW, targetH);
                        }
                        uploadBmp = resized;
                    }

                    byte[] jpegBytes = EncodeJpeg(uploadBmp, jpegQuality);
                    string b64 = Convert.ToBase64String(jpegBytes);

                    Bitmap preview = new Bitmap(uploadBmp);
                    return new CapturedScreen
                    {
                        DataUri = "data:image/jpeg;base64," + b64,
                        ImageBytes = jpegBytes,
                        PreviewBitmap = preview,
                        OriginalWidth = raw.Width,
                        OriginalHeight = raw.Height,
                        EncodedWidth = targetW,
                        EncodedHeight = targetH,
                        PayloadBytes = jpegBytes.LongLength
                    };
                }
                finally
                {
                    if (resized != null)
                    {
                        resized.Dispose();
                    }
                }
            }
        }

        private static byte[] EncodeJpeg(Bitmap bmp, int quality)
        {
            ImageCodecInfo jpegCodec = GetEncoder(ImageFormat.Jpeg);
            using (MemoryStream ms = new MemoryStream())
            {
                if (jpegCodec != null)
                {
                    using (EncoderParameters encParams = new EncoderParameters(1))
                    {
                        encParams.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)quality);
                        bmp.Save(ms, jpegCodec, encParams);
                    }
                }
                else
                {
                    bmp.Save(ms, ImageFormat.Png);
                }
                return ms.ToArray();
            }
        }

        private static ImageCodecInfo GetEncoder(ImageFormat format)
        {
            ImageCodecInfo[] codecs = ImageCodecInfo.GetImageEncoders();
            for (int i = 0; i < codecs.Length; i++)
            {
                if (codecs[i].FormatID == format.Guid)
                {
                    return codecs[i];
                }
            }
            return null;
        }
    }

    public static class OcrHelper
    {
        public static string FindTesseractExe()
        {
            string[] candidates = new string[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Tesseract-OCR", "tesseract.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Tesseract-OCR", "tesseract.exe"),
                "tesseract.exe"
            };

            for (int i = 0; i < candidates.Length; i++)
            {
                if (i < 2 && File.Exists(candidates[i]))
                {
                    return candidates[i];
                }
            }

            // Check PATH
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            string[] dirs = pathEnv.Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < dirs.Length; i++)
            {
                try
                {
                    string full = Path.Combine(dirs[i].Trim(), "tesseract.exe");
                    if (File.Exists(full)) return full;
                }
                catch { }
            }

            return null;
        }

        public static bool TryExtractText(byte[] imageBytes, out string extractedText, out string error)
        {
            extractedText = "";
            error = null;
            if (imageBytes == null || imageBytes.Length == 0)
            {
                error = "No screenshot bytes available for OCR.";
                return false;
            }

            string tesseractPath = FindTesseractExe();
            if (string.IsNullOrEmpty(tesseractPath))
            {
                error = "Tesseract OCR was not found on this PC.";
                return false;
            }

            string tempImg = Path.Combine(Path.GetTempPath(), "typerhyper_ocr_" + Guid.NewGuid().ToString("N") + ".jpg");
            try
            {
                File.WriteAllBytes(tempImg, imageBytes);

                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = tesseractPath;
                psi.Arguments = "\"" + tempImg + "\" stdout --psm 6";
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.CreateNoWindow = true;
                psi.StandardOutputEncoding = Encoding.UTF8;

                using (Process proc = Process.Start(psi))
                {
                    string stdout = proc.StandardOutput.ReadToEnd();
                    string stderr = proc.StandardError.ReadToEnd();
                    if (!proc.WaitForExit(20000))
                    {
                        try { proc.Kill(); } catch { }
                        error = "Tesseract OCR timed out.";
                        return false;
                    }

                    extractedText = (stdout ?? "").Trim();
                    if (proc.ExitCode != 0 && string.IsNullOrEmpty(extractedText))
                    {
                        error = "Tesseract exited with code " + proc.ExitCode + ": " + stderr;
                        return false;
                    }

                    if (string.IsNullOrWhiteSpace(extractedText))
                    {
                        error = "OCR did not detect readable text on screen.";
                        return false;
                    }
                    return true;
                }
            }
            catch (Exception ex)
            {
                error = "OCR failed: " + ex.Message;
                return false;
            }
            finally
            {
                try { if (File.Exists(tempImg)) File.Delete(tempImg); } catch { }
            }
        }
    }
}
