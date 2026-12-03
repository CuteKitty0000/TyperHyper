using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace TyperHyper
{
    public static class OpenRouterClient
    {
        private const string EndpointUrl = "https://openrouter.ai/api/v1/chat/completions";
        private const string ModelsUrl = "https://openrouter.ai/api/v1/models";

        static OpenRouterClient()
        {
            ServicePointManager.Expect100Continue = false;
            ServicePointManager.DefaultConnectionLimit = 8;

            // Ensure TLS 1.2 / 1.3 are enabled on .NET Framework 4.x
            try
            {
                ServicePointManager.SecurityProtocol =
                    (SecurityProtocolType)3072 |
                    (SecurityProtocolType)12288 |
                    SecurityProtocolType.Tls11 |
                    SecurityProtocolType.Tls;
            }
            catch
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
            }
        }

        public static List<string> FetchVisionModels()
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(ModelsUrl);
            req.Method = "GET";
            req.Timeout = 15000;
            req.ReadWriteTimeout = 15000;
            req.Accept = "application/json";

            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (Stream s = resp.GetResponseStream())
            using (StreamReader sr = new StreamReader(s, Encoding.UTF8))
            {
                string json = sr.ReadToEnd();
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                serializer.MaxJsonLength = int.MaxValue;

                Dictionary<string, object> root = serializer.DeserializeObject(json) as Dictionary<string, object>;
                List<string> freeVision = new List<string>();
                List<string> paidVision = new List<string>();

                if (root != null && root.ContainsKey("data"))
                {
                    object[] data = root["data"] as object[];
                    if (data != null)
                    {
                        for (int i = 0; i < data.Length; i++)
                        {
                            Dictionary<string, object> item = data[i] as Dictionary<string, object>;
                            if (item == null || !item.ContainsKey("id")) continue;
                            string id = Convert.ToString(item["id"]);
                            if (string.IsNullOrWhiteSpace(id)) continue;

                            string lowerId = id.ToLowerInvariant();
                            if (lowerId.Contains("rerank") || lowerId.Contains("embed")) continue;

                            Dictionary<string, object> arch = item.ContainsKey("architecture")
                                ? item["architecture"] as Dictionary<string, object>
                                : null;

                            if (!SupportsImageInput(arch) || !SupportsTextOutput(arch)) continue;

                            if (id.EndsWith(":free", StringComparison.OrdinalIgnoreCase))
                            {
                                freeVision.Add(id);
                            }
                            else
                            {
                                paidVision.Add(id);
                            }
                        }
                    }
                }

                freeVision.Sort(StringComparer.OrdinalIgnoreCase);
                paidVision.Sort(StringComparer.OrdinalIgnoreCase);

                List<string> combined = new List<string>(freeVision.Count + paidVision.Count);
                combined.AddRange(freeVision);
                combined.AddRange(paidVision);
                return combined;
            }
        }

        private static bool SupportsImageInput(Dictionary<string, object> arch)
        {
            if (arch == null || !arch.ContainsKey("input_modalities")) return false;
            object[] mods = arch["input_modalities"] as object[];
            if (mods == null) return false;
            for (int i = 0; i < mods.Length; i++)
            {
                if (string.Equals(Convert.ToString(mods[i]), "image", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool SupportsTextOutput(Dictionary<string, object> arch)
        {
            if (arch == null || !arch.ContainsKey("output_modalities")) return true;
            object[] mods = arch["output_modalities"] as object[];
            if (mods == null || mods.Length == 0) return true;
            for (int i = 0; i < mods.Length; i++)
            {
                if (string.Equals(Convert.ToString(mods[i]), "text", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        public static string ProcessScreen(
            AppConfig config,
            string imageDataUri,
            byte[] imageBytes,
            Action<int, string> onProgress,
            CancellationToken cancellationToken)
        {
            if (config == null) throw new ArgumentNullException("config");
            if (string.IsNullOrWhiteSpace(config.ApiKey))
            {
                throw new InvalidOperationException("OpenRouter API key is missing. Enter your key in Settings.");
            }

            string model = (config.Model ?? "").Trim();
            string lowerModel = model.ToLowerInvariant();
            if (lowerModel.Contains("rerank") || lowerModel.Contains("embed"))
            {
                throw new InvalidOperationException(
                    "Model '" + model + "' is a rerank/embedding model and cannot be used with chat/completions.\r\n\r\n" +
                    "Please pick a vision chat model in Settings, for example:\r\n" +
                    "- nvidia/nemotron-3.5-super-vl:free (free vision)\r\n" +
                    "- google/gemma-4-31b-it:free (free vision)\r\n" +
                    "- google/gemini-2.5-flash");
            }

            string payloadJson = BuildVisionRequestJson(model, config.SystemPrompt, imageDataUri);
            try
            {
                return SendChatRequest(config, payloadJson, onProgress, cancellationToken);
            }
            catch (InvalidOperationException ex)
            {
                if (config.AutoOcrFallback && imageBytes != null && LooksLikeImageUnsupportedError(ex.Message))
                {
                    onProgress(15, "Model rejected image input; extracting text via Tesseract OCR...");
                    string ocrText;
                    string ocrErr;
                    if (OcrHelper.TryExtractText(imageBytes, out ocrText, out ocrErr))
                    {
                        onProgress(20, "Sending OCR text to " + model + "...");
                        string textPayload = BuildTextRequestJson(model, config.SystemPrompt, ocrText);
                        return SendChatRequest(config, textPayload, onProgress, cancellationToken);
                    }
                    throw new InvalidOperationException(ex.Message + "\r\n\r\nOCR fallback failed: " + ocrErr, ex);
                }
                throw;
            }
        }

        private static bool LooksLikeImageUnsupportedError(string errorMessage)
        {
            if (string.IsNullOrEmpty(errorMessage)) return false;
            string lower = errorMessage.ToLowerInvariant();
            return lower.Contains("image") ||
                   lower.Contains("vision") ||
                   lower.Contains("multimodal") ||
                   lower.Contains("modality") ||
                   lower.Contains("media") ||
                   lower.Contains("404");
        }

        private static string SendChatRequest(
            AppConfig config,
            string payloadJson,
            Action<int, string> onProgress,
            CancellationToken cancellationToken)
        {
            const int maxAttempts = 2;
            for (int attempt = 1; attempt <= maxAttempts; attempt++)
            {
                try
                {
                    return SendChatRequestOnce(config, payloadJson, onProgress, cancellationToken);
                }
                catch (TransientApiException tex)
                {
                    if (attempt >= maxAttempts || cancellationToken.IsCancellationRequested)
                    {
                        throw new InvalidOperationException(tex.Message, tex);
                    }
                    onProgress(14, "Transient OpenRouter response (" + tex.StatusCode + "), retrying...");
                    if (cancellationToken.WaitHandle.WaitOne(1200))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                    }
                }
            }
            throw new InvalidOperationException("Request failed after retry.");
        }

        private sealed class TransientApiException : Exception
        {
            public int StatusCode { get; private set; }
            public TransientApiException(int statusCode, string message) : base(message)
            {
                StatusCode = statusCode;
            }
        }

        private static string SendChatRequestOnce(
            AppConfig config,
            string payloadJson,
            Action<int, string> onProgress,
            CancellationToken cancellationToken)
        {
            byte[] payloadBytes = Encoding.UTF8.GetBytes(payloadJson);

            onProgress(12, "Connecting to OpenRouter (" + config.Model + ")...");

            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(EndpointUrl);
            request.Method = "POST";
            request.ContentType = "application/json";
            request.Accept = "text/event-stream";
            request.Timeout = 120000;
            request.ReadWriteTimeout = 120000;
            request.Headers["Authorization"] = "Bearer " + config.ApiKey.Trim();
            request.Headers["HTTP-Referer"] = "https://github.com/TyperHyper";
            request.Headers["X-Title"] = "TyperHyper";
            request.ContentLength = payloadBytes.Length;

            using (CancellationTokenRegistration ctr = cancellationToken.Register(delegate { request.Abort(); }))
            {
                using (Stream reqStream = request.GetRequestStream())
                {
                    reqStream.Write(payloadBytes, 0, payloadBytes.Length);
                }

                onProgress(20, "Waiting for model response...");

                // Background ticker smoothly advances 20% -> 38% while waiting for first token
                int currentPercent = 20;
                bool firstTokenReceived = false;
                object progressLock = new object();

                using (Timer waitTicker = new Timer(delegate
                {
                    lock (progressLock)
                    {
                        if (!firstTokenReceived && !cancellationToken.IsCancellationRequested && currentPercent < 38)
                        {
                            currentPercent += 2;
                            onProgress(currentPercent, "Model is analyzing screen...");
                        }
                    }
                }, null, 600, 600))
                {
                    HttpWebResponse response = null;
                    try
                    {
                        response = (HttpWebResponse)request.GetResponse();
                    }
                    catch (WebException wex)
                    {
                        if (cancellationToken.IsCancellationRequested)
                        {
                            throw new OperationCanceledException("Request cancelled.", cancellationToken);
                        }
                        int statusCode = 0;
                        HttpWebResponse errResp = wex.Response as HttpWebResponse;
                        if (errResp != null)
                        {
                            statusCode = (int)errResp.StatusCode;
                        }
                        string errBody = ReadErrorResponse(wex);
                        string msg = ExtractApiErrorMessage(errBody, wex.Message);
                        if (statusCode == 429 || statusCode == 502 || statusCode == 503 || statusCode == 504 ||
                            wex.Status == WebExceptionStatus.Timeout || wex.Status == WebExceptionStatus.ConnectionClosed)
                        {
                            throw new TransientApiException(statusCode, msg);
                        }
                        throw new InvalidOperationException(msg);
                    }

                    using (response)
                    using (Stream respStream = response.GetResponseStream())
                    using (StreamReader reader = new StreamReader(respStream, Encoding.UTF8))
                    {
                        JavaScriptSerializer serializer = new JavaScriptSerializer();
                        serializer.MaxJsonLength = int.MaxValue;

                        StringBuilder contentBuilder = new StringBuilder();
                        StringBuilder reasoningBuilder = new StringBuilder();
                        StringBuilder nonSseBuffer = new StringBuilder();
                        bool sawSseLine = false;

                        string line;
                        while ((line = reader.ReadLine()) != null)
                        {
                            cancellationToken.ThrowIfCancellationRequested();

                            if (line.StartsWith("data:", StringComparison.Ordinal))
                            {
                                sawSseLine = true;
                                string data = line.Substring(5).Trim();
                                if (data.Length == 0)
                                {
                                    continue;
                                }
                                if (data == "[DONE]")
                                {
                                    break;
                                }

                                string chunkText;
                                string chunkReasoning;
                                string apiError;
                                ParseSseChunk(serializer, data, out chunkText, out chunkReasoning, out apiError);

                                if (!string.IsNullOrEmpty(apiError))
                                {
                                    throw new InvalidOperationException("OpenRouter error: " + apiError);
                                }

                                bool hasNewText = false;
                                if (!string.IsNullOrEmpty(chunkText))
                                {
                                    contentBuilder.Append(chunkText);
                                    hasNewText = true;
                                }
                                if (!string.IsNullOrEmpty(chunkReasoning))
                                {
                                    reasoningBuilder.Append(chunkReasoning);
                                    hasNewText = true;
                                }

                                if (hasNewText)
                                {
                                    lock (progressLock)
                                    {
                                        firstTokenReceived = true;
                                        int totalChars = contentBuilder.Length + reasoningBuilder.Length;
                                        int pct = 38 + (int)Math.Round(59.0 * (1.0 - Math.Exp(-totalChars / 700.0)));
                                        if (pct > 97) pct = 97;
                                        if (pct > currentPercent)
                                        {
                                            currentPercent = pct;
                                            onProgress(currentPercent, "Generating answer...");
                                        }
                                    }
                                }
                            }
                            else if (!sawSseLine && line.Trim().Length > 0)
                            {
                                nonSseBuffer.AppendLine(line);
                            }
                        }

                        string finalText = contentBuilder.ToString();
                        if (!sawSseLine && nonSseBuffer.Length > 0)
                        {
                            finalText = ParseNonStreamingResponse(serializer, nonSseBuffer.ToString());
                        }
                        else if (string.IsNullOrWhiteSpace(finalText) && reasoningBuilder.Length > 0)
                        {
                            finalText = reasoningBuilder.ToString();
                        }

                        if (config.StripMarkdownFences)
                        {
                            finalText = StripMarkdownCodeFences(finalText);
                        }

                        return finalText.Trim();
                    }
                }
            }
        }

        private static string BuildVisionRequestJson(string model, string systemPrompt, string imageDataUri)
        {
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            serializer.MaxJsonLength = int.MaxValue;

            var userContent = new object[]
            {
                new Dictionary<string, object>
                {
                    { "type", "text" },
                    { "text", "Process the whole screen content shown in this screenshot and provide the answer." }
                },
                new Dictionary<string, object>
                {
                    { "type", "image_url" },
                    { "image_url", new Dictionary<string, object> { { "url", imageDataUri } } }
                }
            };

            var messages = new List<object>();
            if (!string.IsNullOrWhiteSpace(systemPrompt))
            {
                messages.Add(new Dictionary<string, object>
                {
                    { "role", "system" },
                    { "content", systemPrompt }
                });
            }
            messages.Add(new Dictionary<string, object>
            {
                { "role", "user" },
                { "content", userContent }
            });

            var body = new Dictionary<string, object>
            {
                { "model", model },
                { "stream", true },
                { "messages", messages }
            };

            return serializer.Serialize(body);
        }

        private static string BuildTextRequestJson(string model, string systemPrompt, string extractedScreenText)
        {
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            serializer.MaxJsonLength = int.MaxValue;

            var messages = new List<object>();
            if (!string.IsNullOrWhiteSpace(systemPrompt))
            {
                messages.Add(new Dictionary<string, object>
                {
                    { "role", "system" },
                    { "content", systemPrompt }
                });
            }
            messages.Add(new Dictionary<string, object>
            {
                { "role", "user" },
                { "content", "Process the following OCR-extracted text from the screen and provide the answer:\n\n" + extractedScreenText }
            });

            var body = new Dictionary<string, object>
            {
                { "model", model },
                { "stream", true },
                { "messages", messages }
            };

            return serializer.Serialize(body);
        }

        private static void ParseSseChunk(
            JavaScriptSerializer serializer,
            string json,
            out string content,
            out string reasoning,
            out string errorMessage)
        {
            content = null;
            reasoning = null;
            errorMessage = null;

            Dictionary<string, object> root = serializer.DeserializeObject(json) as Dictionary<string, object>;
            if (root == null) return;

            if (root.ContainsKey("error"))
            {
                Dictionary<string, object> errObj = root["error"] as Dictionary<string, object>;
                if (errObj != null && errObj.ContainsKey("message"))
                {
                    errorMessage = Convert.ToString(errObj["message"]);
                }
                else
                {
                    errorMessage = Convert.ToString(root["error"]);
                }
                return;
            }

            if (!root.ContainsKey("choices")) return;
            object[] choices = root["choices"] as object[];
            if (choices == null || choices.Length == 0) return;

            Dictionary<string, object> firstChoice = choices[0] as Dictionary<string, object>;
            if (firstChoice == null) return;

            Dictionary<string, object> delta = null;
            if (firstChoice.ContainsKey("delta"))
            {
                delta = firstChoice["delta"] as Dictionary<string, object>;
            }
            else if (firstChoice.ContainsKey("message"))
            {
                delta = firstChoice["message"] as Dictionary<string, object>;
            }

            if (delta == null) return;

            if (delta.ContainsKey("content") && delta["content"] != null)
            {
                content = Convert.ToString(delta["content"]);
            }
            if (delta.ContainsKey("reasoning") && delta["reasoning"] != null)
            {
                reasoning = Convert.ToString(delta["reasoning"]);
            }
        }

        private static string ParseNonStreamingResponse(JavaScriptSerializer serializer, string json)
        {
            Dictionary<string, object> root = serializer.DeserializeObject(json) as Dictionary<string, object>;
            if (root == null) return json;

            if (root.ContainsKey("error"))
            {
                throw new InvalidOperationException(ExtractApiErrorMessage(json, "API error"));
            }

            object[] choices = root.ContainsKey("choices") ? root["choices"] as object[] : null;
            if (choices != null && choices.Length > 0)
            {
                Dictionary<string, object> first = choices[0] as Dictionary<string, object>;
                if (first != null && first.ContainsKey("message"))
                {
                    Dictionary<string, object> msg = first["message"] as Dictionary<string, object>;
                    if (msg != null && msg.ContainsKey("content") && msg["content"] != null)
                    {
                        return Convert.ToString(msg["content"]);
                    }
                }
            }
            return "";
        }

        private static string ReadErrorResponse(WebException wex)
        {
            if (wex.Response == null) return null;
            try
            {
                using (Stream s = wex.Response.GetResponseStream())
                using (StreamReader sr = new StreamReader(s, Encoding.UTF8))
                {
                    return sr.ReadToEnd();
                }
            }
            catch
            {
                return null;
            }
        }

        private static string ExtractApiErrorMessage(string body, string fallback)
        {
            if (string.IsNullOrWhiteSpace(body)) return fallback;
            try
            {
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                Dictionary<string, object> root = serializer.DeserializeObject(body) as Dictionary<string, object>;
                if (root != null && root.ContainsKey("error"))
                {
                    Dictionary<string, object> errObj = root["error"] as Dictionary<string, object>;
                    if (errObj != null && errObj.ContainsKey("message"))
                    {
                        return "OpenRouter API error: " + Convert.ToString(errObj["message"]);
                    }
                }
            }
            catch
            {
            }
            return fallback + " (" + body.Trim() + ")";
        }

        public static string StripMarkdownCodeFences(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            string trimmed = text.Trim();

            if (trimmed.StartsWith("```"))
            {
                int firstNewline = trimmed.IndexOf('\n');
                if (firstNewline >= 0)
                {
                    int lastFence = trimmed.LastIndexOf("```");
                    if (lastFence > firstNewline)
                    {
                        string inner = trimmed.Substring(firstNewline + 1, lastFence - firstNewline - 1);
                        return inner.Trim();
                    }
                }
            }

            return trimmed;
        }
    }
}
