using QRCoder;
using System;
using System.IO;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Linq;
using static BBDown.BBDownUtil;
using static BBDown.Core.Logger;
using System.Text;
using System.Text.Json;
using System.Net.Http;
using BBDown.Core.Util;

namespace BBDown
{
    internal class BBDownLoginUtil
    {
        public static async Task<string> GetLoginStatusAsync(string qrcodeKey)
        {
            string queryUrl = $"https://passport.bilibili.com/x/passport-login/web/qrcode/poll?qrcode_key={qrcodeKey}&source=main-fe-header";
            return await HTTPUtil.GetWebSourceAsync(queryUrl);
        }

        public static async Task LoginWEB()
        {
            try
            {
                Log("获取登录地址...");
                string loginUrl = "https://passport.bilibili.com/x/passport-login/web/qrcode/generate?source=main-fe-header";
                string url = JsonDocument.Parse(await HTTPUtil.GetWebSourceAsync(loginUrl)).RootElement.GetProperty("data").GetProperty("url").ToString();
                string qrcodeKey = GetQueryString("qrcode_key", url);
                //Log(oauthKey);
                //Log(url);
                bool flag = false;
                Log("生成二维码...");
                QRCodeGenerator qrGenerator = new();
                QRCodeData qrCodeData = qrGenerator.CreateQrCode(url, QRCodeGenerator.ECCLevel.Q);
                PngByteQRCode pngByteCode = new(qrCodeData);
                File.WriteAllBytes("qrcode.png", pngByteCode.GetGraphic(7));
                Log("生成二维码成功: qrcode.png, 请打开并扫描, 或扫描打印的二维码");
                var consoleQRCode = new ConsoleQRCode(qrCodeData);
                consoleQRCode.GetGraphic();

                while (true)
                {
                    await Task.Delay(1000);
                    string w = await GetLoginStatusAsync(qrcodeKey);
                    int code = JsonDocument.Parse(w).RootElement.GetProperty("data").GetProperty("code").GetInt32();
                    if (code == 86038)
                    {
                        LogColor("二维码已过期, 请重新执行登录指令.");
                        break;
                    }
                    else if (code == 86101) //等待扫码
                    {
                        continue;
                    }
                    else if (code == 86090) //等待确认
                    {
                        if (!flag)
                        {
                            Log("扫码成功, 请确认...");
                            flag = !flag;
                        }
                    }
                    else
                    {
                        string cc = JsonDocument.Parse(w).RootElement.GetProperty("data").GetProperty("url").ToString();
                        string cookieStr;
                        if (!string.IsNullOrEmpty(GetQueryString("SESSDATA", cc)))
                        {
                            // 旧流程: 登录成功后的返回 URL 查询串本身就是 Cookie
                            cookieStr = cc[(cc.IndexOf('?') + 1)..].Replace("&", ";");
                        }
                        else if (!string.IsNullOrEmpty(GetQueryString("ticket", cc)))
                        {
                            // 新流程: 返回的只是有效期极短的一次性跨域 ticket,
                            // 必须访问跨域确认地址, 从 Set-Cookie 响应头里收下真正的登录态
                            Log("登录成功, 正在用跨域 ticket 换取 Cookie...");
                            var cookies = await ExchangeCrossDomainTicketAsync(GetQueryString("ticket", cc), GetQueryString("gourl", cc));
                            if (!cookies.ContainsKey("SESSDATA"))
                            {
                                LogError("换取 Cookie 失败: 未收到 SESSDATA, 请重新执行登录指令.");
                                File.Delete("qrcode.png");
                                break;
                            }
                            cookieStr = string.Join(";", cookies.Select(kv => $"{kv.Key}={kv.Value}"));
                        }
                        else
                        {
                            LogError("登录返回内容无法识别, 请重新执行登录指令.");
                            File.Delete("qrcode.png");
                            break;
                        }
                        //导出cookie, 转义英文逗号 否则部分场景会出问题
                        cookieStr = cookieStr.Replace(",", "%2C");
                        Log("登录成功: SESSDATA=" + GetQueryString("SESSDATA", cookieStr));
                        File.WriteAllText(Path.Combine(Program.APP_DIR, "BBDown.data"), cookieStr);
                        File.Delete("qrcode.png");
                        break;
                    }
                }
            }
            catch (Exception e) { LogError(e.Message); }
        }

        /// <summary>
    /// 用扫码登录返回的跨域 ticket 换取真实登录 Cookie:
    /// 访问 passport 的 crossDomain 地址(手动跟随重定向), 收集每一跳响应头中的 Set-Cookie.
    /// </summary>
    private static async Task<Dictionary<string, string>> ExchangeCrossDomainTicketAsync(string ticket, string gourl)
    {
        var cookies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(gourl)) gourl = "https://www.bilibili.com";
        string t = Uri.EscapeDataString(ticket);
        string g = Uri.EscapeDataString(gourl);
        string[] urls =
        {
            $"https://passport.biligame.com/x/passport-login/web/crossDomain?ticket={t}&gourl={g}",
            $"https://passport.bilibili.com/x/passport-login/web/crossDomain?ticket={t}&gourl={g}",
            $"https://passport.biligame.com/crossDomain?ticket={t}&gourl={g}",
        };
        using var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = System.Net.DecompressionMethods.All
        };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
        foreach (string start in urls)
        {
            string current = start;
            for (int hop = 0; hop < 8 && !string.IsNullOrEmpty(current); hop++)
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, current);
                req.Headers.TryAddWithoutValidation("User-Agent", HTTPUtil.UserAgent);
                req.Headers.TryAddWithoutValidation("Referer", "https://passport.bilibili.com/");
                HttpResponseMessage resp;
                try { resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead); }
                catch (Exception e) { LogDebug("跨域确认请求失败: {0}", e.Message); break; }
                using (resp)
                {
                    if (resp.Headers.TryGetValues("Set-Cookie", out var values))
                    {
                        foreach (string v in values)
                        {
                            string pair = v.Split(';')[0];
                            int idx = pair.IndexOf('=');
                            if (idx <= 0) continue;
                            string name = pair[..idx].Trim();
                            string value = pair[(idx + 1)..].Trim();
                            if (name.Length > 0 && value.Length > 0) cookies[name] = value;
                        }
                    }
                    if (cookies.ContainsKey("SESSDATA")) break;
                    if ((int)resp.StatusCode is >= 300 and < 400 && resp.Headers.Location != null)
                    {
                        current = resp.Headers.Location.IsAbsoluteUri
                            ? resp.Headers.Location.ToString()
                            : new Uri(new Uri(current), resp.Headers.Location).ToString();
                        continue;
                    }
                    break;
                }
            }
            if (cookies.ContainsKey("SESSDATA")) break;
        }
        return cookies;
    }

    public static async Task LoginTV()
        {
            try
            {
                string loginUrl = "https://passport.snm0516.aisee.tv/x/passport-tv-login/qrcode/auth_code";
                string pollUrl = "https://passport.bilibili.com/x/passport-tv-login/qrcode/poll";
                var parms = GetTVLoginParms();
                Log("获取登录地址...");
                byte[] responseArray = await (await HTTPUtil.AppHttpClient.PostAsync(loginUrl, new FormUrlEncodedContent(parms.ToDictionary()))).Content.ReadAsByteArrayAsync();
                string web = Encoding.UTF8.GetString(responseArray);
                string url = JsonDocument.Parse(web).RootElement.GetProperty("data").GetProperty("url").ToString();
                string authCode = JsonDocument.Parse(web).RootElement.GetProperty("data").GetProperty("auth_code").ToString();
                Log("生成二维码...");
                QRCodeGenerator qrGenerator = new();
                QRCodeData qrCodeData = qrGenerator.CreateQrCode(url, QRCodeGenerator.ECCLevel.Q);
                PngByteQRCode pngByteCode = new(qrCodeData);
                File.WriteAllBytes("qrcode.png", pngByteCode.GetGraphic(7));
                Log("生成二维码成功: qrcode.png, 请打开并扫描, 或扫描打印的二维码");
                var consoleQRCode = new ConsoleQRCode(qrCodeData);
                consoleQRCode.GetGraphic();
                parms.Set("auth_code", authCode);
                parms.Set("ts", GetTimeStamp(true));
                parms.Remove("sign");
                parms.Add("sign", GetSign(ToQueryString(parms)));
                while (true)
                {
                    await Task.Delay(1000);
                    responseArray = await (await HTTPUtil.AppHttpClient.PostAsync(pollUrl, new FormUrlEncodedContent(parms.ToDictionary()))).Content.ReadAsByteArrayAsync();
                    web = Encoding.UTF8.GetString(responseArray);
                    string code = JsonDocument.Parse(web).RootElement.GetProperty("code").ToString();
                    if (code == "86038")
                    {
                        LogColor("二维码已过期, 请重新执行登录指令.");
                        break;
                    }
                    else if (code == "86039") //等待扫码
                    {
                        continue;
                    }
                    else
                    {
                        string cc = JsonDocument.Parse(web).RootElement.GetProperty("data").GetProperty("access_token").ToString();
                        Log("登录成功: AccessToken=" + cc);
                        //导出cookie
                        File.WriteAllText(Path.Combine(Program.APP_DIR, "BBDownTV.data"), "access_token=" + cc);
                        File.Delete("qrcode.png");
                        break;
                    }
                }
            }
            catch (Exception e) { LogError(e.Message); }
        }
    }
}
