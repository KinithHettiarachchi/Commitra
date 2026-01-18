using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml;
// Uncomment after adding SharpSvn via NuGet if you want to use it
// using SharpSvn;

namespace Commitra
{
    public partial class FrmMain : Form
    {
        private HttpListener? _listener;
        private CancellationTokenSource? _cts;
        private Task? _serverTask;

        public FrmMain()
        {
            InitializeComponent();
        }

        private async void btnStartWebServer_Click(object? sender, EventArgs e)
        {
            if (_listener != null)
            {
                MessageBox.Show("Web server is already running.", "Info", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var portText = txtWebPort.Text.Trim();
            var svnUrl = txtSVNURL.Text.Trim();

            if (!int.TryParse(portText, out var port) || port <= 0 || port > 65535)
            {
                MessageBox.Show("Please provide a valid port number (1-65535).", "Invalid Port", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (string.IsNullOrWhiteSpace(svnUrl))
            {
                MessageBox.Show("Please provide a valid SVN URL.", "Invalid SVN URL", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            try
            {
                _cts = new CancellationTokenSource();
                _listener = new HttpListener();
                _listener.Prefixes.Add($"http://+:{port}/");
                _listener.Start();

                _serverTask = Task.Run(() => RunServerAsync(_listener, svnUrl, _cts.Token));

                MessageBox.Show($"Web server started on http://localhost:{port}/", "Server Started", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (HttpListenerException hlex)
            {
                _listener = null;
                _cts?.Dispose();
                _cts = null;
                MessageBox.Show($"Failed to start web server. {hlex.Message}\nTry running as Administrator or use a different port.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch (Exception ex)
            {
                _listener = null;
                _cts?.Dispose();
                _cts = null;
                MessageBox.Show($"Unexpected error starting web server: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            try
            {
                _cts?.Cancel();
                _listener?.Stop();
                _listener?.Close();
                _serverTask?.Wait(1000);
            }
            catch { }
            finally
            {
                _serverTask = null;
                _listener = null;
                _cts?.Dispose();
                _cts = null;
            }
        }

        private static async Task RunServerAsync(HttpListener listener, string svnUrl, CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                HttpListenerContext? ctx = null;
                try
                {
                    ctx = await listener.GetContextAsync();
                }
                catch (ObjectDisposedException) { break; }
                catch (HttpListenerException) { break; }
                catch { continue; }

                _ = Task.Run(async () =>
                {
                    try
                    {
                        var req = ctx.Request;
                        var resp = ctx.Response;

                        var path = req.Url?.AbsolutePath ?? "/";
                        if (path.Equals("/favicon.ico", StringComparison.OrdinalIgnoreCase))
                        {
                            resp.StatusCode = 204; resp.Close(); return;
                        }

                        if (path.Equals("/api/headrev", StringComparison.OrdinalIgnoreCase))
                        {
                            try
                            {
                                var head = await GetHeadRevisionAsync(svnUrl, ct);
                                var json = "{\"headRev\":\"" + JsonEscape(head) + "\"}";
                                await WriteUtf8(resp, "application/json; charset=utf-8", json, ct);
                            }
                            catch (Exception ex)
                            {
                                var json = "{\"error\":\"" + JsonEscape(ex.Message) + "\"}";
                                await WriteUtf8(resp, "application/json; charset=utf-8", json, ct);
                            }
                            return;
                        }

                        if (path.Equals("/api/log", StringComparison.OrdinalIgnoreCase))
                        {
                            try
                            {
                                var startRev = req.QueryString["startRev"];
                                int take = int.TryParse(req.QueryString["take"], out var t) ? t : 20;
                                var result = await GetSvnHistoryByRevisionAsync(svnUrl, ct, startRev, take, includeChangedPaths: true);
                                var json = BuildJsonWithPaging(result.items, result.nextStartRev);
                                await WriteUtf8(resp, "application/json; charset=utf-8", json, ct);
                            }
                            catch (Exception ex)
                            {
                                var json = "{\"error\":\"" + JsonEscape(ex.Message) + "\"}";
                                await WriteUtf8(resp, "application/json; charset=utf-8", json, ct);
                            }
                            return;
                        }

                        if (path.Equals("/api/file", StringComparison.OrdinalIgnoreCase))
                        {
                            try
                            {
                                var file = req.QueryString["path"] ?? "";
                                var rev = req.QueryString["rev"] ?? "";
                                var content = await GetFileContentAsync(svnUrl, file, rev, ct);
                                var json = "{\"path\":\"" + JsonEscape(file) + "\",\"rev\":\"" + JsonEscape(rev) + "\",\"content\":\"" + JsonEscape(content) + "\"}";
                                await WriteUtf8(resp, "application/json; charset=utf-8", json, ct);
                            }
                            catch (Exception ex)
                            {
                                var json = "{\"error\":\"" + JsonEscape(ex.Message) + "\"}";
                                await WriteUtf8(resp, "application/json; charset=utf-8", json, ct);
                            }
                            return;
                        }

                        if (path.Equals("/api/filelog", StringComparison.OrdinalIgnoreCase))
                        {
                            try
                            {
                                var file = req.QueryString["path"] ?? "";
                                var startRev = req.QueryString["startRev"];
                                int take = int.TryParse(req.QueryString["take"], out var t) ? t : 20;
                                var result = await GetFileHistoryByRevisionAsync(svnUrl, file, ct, startRev, take);
                                var json = BuildJsonWithPaging(result.items, result.nextStartRev);
                                await WriteUtf8(resp, "application/json; charset=utf-8", json, ct);
                            }
                            catch (Exception ex)
                            {
                                var json = "{\"error\":\"" + JsonEscape(ex.Message) + "\"}";
                                await WriteUtf8(resp, "application/json; charset=utf-8", json, ct);
                            }
                            return;
                        }

                        if (path.Equals("/api/diff", StringComparison.OrdinalIgnoreCase))
                        {
                            try
                            {
                                var file = req.QueryString["path"] ?? "";
                                var rev1 = req.QueryString["rev1"] ?? "";
                                var rev2 = req.QueryString["rev2"] ?? "";
                                var diff = await GetFileDiffAsync(svnUrl, file, rev1, rev2, ct);
                                var json = "{\"path\":\"" + JsonEscape(file) + "\",\"rev1\":\"" + JsonEscape(rev1) + "\",\"rev2\":\"" + JsonEscape(rev2) + "\",\"diff\":\"" + JsonEscape(diff) + "\"}";
                                await WriteUtf8(resp, "application/json; charset=utf-8", json, ct);
                            }
                            catch (Exception ex)
                            {
                                var json = "{\"error\":\"" + JsonEscape(ex.Message) + "\"}";
                                await WriteUtf8(resp, "application/json; charset=utf-8", json, ct);
                            }
                            return;
                        }

                        var html = BuildHtmlPage(svnUrl);
                        await WriteUtf8(resp, "text/html; charset=utf-8", html, ct);
                    }
                    catch
                    {
                        try { ctx.Response.StatusCode = 500; ctx.Response.Close(); } catch { }
                    }
                }, ct);
            }
        }

        private static async Task WriteUtf8(HttpListenerResponse resp, string contentType, string text, CancellationToken ct)
        {
            var buffer = Encoding.UTF8.GetBytes(text);
            resp.ContentType = contentType;
            resp.ContentLength64 = buffer.Length;
            await resp.OutputStream.WriteAsync(buffer.AsMemory(0, buffer.Length), ct);
            resp.Close();
        }

        private static async Task<string> GetHeadRevisionAsync(string svnUrl, CancellationToken ct)
        {
            var stdout = await RunSvnAsync($"info --xml \"{svnUrl}\"", ct);
            var doc = new XmlDocument();
            doc.LoadXml(stdout);
            var entry = doc.SelectSingleNode("//entry");
            var rev = entry?.Attributes?["revision"]?.Value;
            if (!string.IsNullOrEmpty(rev)) return rev!;
            throw new InvalidOperationException("Failed to read HEAD revision.");
        }

        private static async Task<(List<SvnCommit> items, string nextStartRev)> GetSvnHistoryByRevisionAsync(string svnUrl, CancellationToken ct, string? startRev, int take, bool includeChangedPaths)
        {
            if (string.IsNullOrEmpty(startRev))
                startRev = await GetHeadRevisionAsync(svnUrl, ct);

            var result = new List<SvnCommit>();
            string nextStartRev = "";

            var args = new StringBuilder();
            args.Append("log --xml ");
            if (includeChangedPaths) args.Append("-v ");
            args.Append($"--limit {take} ");
            args.Append($"-r {startRev}:1 ");
            args.Append($"\"{svnUrl}\"");

            var stdout = await RunSvnAsync(args.ToString(), ct);
            var doc = new XmlDocument();
            doc.LoadXml(stdout);
            var logEntries = doc.SelectNodes("//logentry");
            if (logEntries != null)
            {
                foreach (XmlNode entry in logEntries)
                {
                    var revAttr = entry.Attributes?["revision"]?.Value ?? "";
                    var author = entry.SelectSingleNode("author")?.InnerText ?? "Unknown";
                    var msg = entry.SelectSingleNode("msg")?.InnerText ?? "";
                    var dateText = entry.SelectSingleNode("date")?.InnerText ?? "";
                    DateTime date = DateTime.MinValue;
                    if (DateTime.TryParse(dateText, out var parsed)) date = parsed.ToLocalTime();

                    var changed = new List<SvnChangedPath>();
                    if (includeChangedPaths)
                    {
                        var paths = entry.SelectNodes("paths/path");
                        if (paths != null)
                        {
                            foreach (XmlNode p in paths)
                            {
                                var action = p.Attributes?["action"]?.Value ?? "";
                                var kind = p.Attributes?["kind"]?.Value ?? "";
                                var file = p.InnerText ?? "";
                                changed.Add(new SvnChangedPath { Path = file, Action = action, Kind = kind });
                            }
                        }
                    }

                    result.Add(new SvnCommit
                    {
                        Revision = revAttr,
                        Date = date,
                        Author = author,
                        Message = msg.Trim(),
                        ChangedPaths = changed
                    });
                }

                if (result.Count > 0)
                {
                    if (int.TryParse(result[^1].Revision, out var lastRev))
                        nextStartRev = Math.Max(lastRev - 1, 1).ToString();
                }
                else
                {
                    nextStartRev = "1";
                }
            }

            return (result, nextStartRev);
        }

        private static async Task<(List<SvnCommit> items, string nextStartRev)> GetFileHistoryByRevisionAsync(string svnUrl, string filePath, CancellationToken ct, string? startRev, int take)
        {
            if (string.IsNullOrEmpty(startRev))
                startRev = await GetHeadRevisionAsync($"{svnUrl}/{filePath}", ct);

            var result = new List<SvnCommit>();
            string nextStartRev = "";

            var args = new StringBuilder();
            args.Append($"log --xml --limit {take} -r {startRev}:1 ");
            args.Append($"\"{svnUrl}/{filePath}\"");
            var stdout = await RunSvnAsync(args.ToString(), ct);

            var doc = new XmlDocument();
            doc.LoadXml(stdout);
            var logEntries = doc.SelectNodes("//logentry");
            if (logEntries != null)
            {
                foreach (XmlNode entry in logEntries)
                {
                    var revAttr = entry.Attributes?["revision"]?.Value ?? "";
                    var author = entry.SelectSingleNode("author")?.InnerText ?? "Unknown";
                    var msg = entry.SelectSingleNode("msg")?.InnerText ?? "";
                    var dateText = entry.SelectSingleNode("date")?.InnerText ?? "";
                    DateTime date = DateTime.MinValue;
                    if (DateTime.TryParse(dateText, out var parsed)) date = parsed.ToLocalTime();

                    result.Add(new SvnCommit
                    {
                        Revision = revAttr,
                        Date = date,
                        Author = author,
                        Message = msg.Trim()
                    });
                }

                if (result.Count > 0 && int.TryParse(result[^1].Revision, out var lastRev))
                    nextStartRev = Math.Max(lastRev - 1, 1).ToString();
                else
                    nextStartRev = "1";
            }

            return (result, nextStartRev);
        }

        private static async Task<string> GetFileContentAsync(string svnUrl, string path, string rev, CancellationToken ct)
        {
            var full = $"{svnUrl}/{path}".Replace("\\", "/");
            var args = string.IsNullOrEmpty(rev) ? $"cat \"{full}\"" : $"cat -r {rev} \"{full}\"";
            return await RunSvnAsync(args, ct);
        }

        private static async Task<string> GetFileDiffAsync(string svnUrl, string path, string rev1, string rev2, CancellationToken ct)
        {
            var full = $"{svnUrl}/{path}".Replace("\\", "/");
            string args;
            if (!string.IsNullOrEmpty(rev1) && !string.IsNullOrEmpty(rev2))
                args = $"diff -r {rev1}:{rev2} \"{full}\"";
            else if (!string.IsNullOrEmpty(rev1))
                args = $"diff -c {rev1} \"{full}\"";
            else
                throw new InvalidOperationException("No revisions provided.");
            return await RunSvnAsync(args, ct);
        }

        private static async Task<string> RunSvnAsync(string arguments, CancellationToken ct)
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "svn",
                Arguments = arguments,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var proc = new Process { StartInfo = startInfo };
            proc.Start();
            var stdoutTask = proc.StandardOutput.ReadToEndAsync();
            var stderrTask = proc.StandardError.ReadToEndAsync();
            await proc.WaitForExitAsync(ct);
            var stdout = await stdoutTask;
            var stderr = await stderrTask;
            if (proc.ExitCode != 0) throw new InvalidOperationException(stderr.Trim().Length > 0 ? stderr : "svn command failed.");
            return stdout;
        }

        private static string BuildHtmlPage(string svnUrl)
        {
            var sb = new StringBuilder();
            sb.Append("<!DOCTYPE html><html lang='en'><head><meta charset='utf-8'/>");
            sb.Append("<meta name='viewport' content='width=device-width, initial-scale=1'/>");
            sb.Append("<title>Commitra - SVN History</title>");
            sb.Append("<link rel='preconnect' href='https://fonts.googleapis.com'><link rel='preconnect' href='https://fonts.gstatic.com' crossorigin>");
            sb.Append("<link href='https://fonts.googleapis.com/css2?family=Inter:wght@400;600&display=swap' rel='stylesheet'>");
            sb.Append("<link rel='stylesheet' href='https://cdnjs.cloudflare.com/ajax/libs/font-awesome/6.5.0/css/all.min.css' crossorigin='anonymous' referrerpolicy='no-referrer'/>");
            // highlight.js styles and script
            sb.Append("<link rel='stylesheet' href='https://cdnjs.cloudflare.com/ajax/libs/highlight.js/11.9.0/styles/github-dark.min.css' crossorigin='anonymous' referrerpolicy='no-referrer'/>");
            sb.Append("<script src='https://cdnjs.cloudflare.com/ajax/libs/highlight.js/11.9.0/highlight.min.js' crossorigin='anonymous' referrerpolicy='no-referrer'></script>");
            sb.Append("<style>");
            sb.Append(":root{--bg:#0b1118;--panel:#0f1722;--muted:#94a3b8;--text:#e6f1ff;--accent:#5ec1ff;--border:#1d2733;--green:#2f855a;--greenText:#ffffff;--chipBg:#0b1320;--chipBorder:#1a2a3d;--addBg:#0e2c1f;--addBorder:#2f855a;--delBg:#2b1216;--delBorder:#c53030;--modBg:#122238;--modBorder:#3182ce}");
            sb.Append("html,body{height:100%}body{margin:0;font-family:'Inter',system-ui,-apple-system,'Segoe UI',Roboto,Arial,sans-serif;background:linear-gradient(180deg,#091017 0%,#0b1118 100%);color:var(--text)}");
            sb.Append(".header{padding:16px;background:var(--panel);border-bottom:1px solid var(--border)}");
            sb.Append(".header .title{display:flex;align-items:center;gap:12px;font-weight:600;font-size:20px}");
            sb.Append(".svn-url{font-family:ui-monospace,Menlo,Consolas,'Liberation Mono',monospace;color:var(--accent);background:#071423;border:1px dashed #17304a;padding:6px 10px;border-radius:8px;word-break:break-all}");
            sb.Append(".layout{display:grid;grid-template-columns:0.4fr 0.6fr;gap:0;min-height:calc(100vh - 64px)}");
            sb.Append(".panel{background:var(--panel);border-right:1px solid var(--border)}");
            // LEFT PANEL: header, body scroll, footer
            sb.Append(".left{display:grid;grid-template-rows:auto 1fr auto;min-height:100%}");
            sb.Append(".table{width:100%;border-collapse:collapse} .thead{position:sticky;top:0;background:#0d1622;border-bottom:1px solid var(--border);z-index:2}");
            sb.Append(".th,.td{padding:10px 12px;border-bottom:1px solid var(--border);font-size:13px} .th{color:var(--muted);text-transform:uppercase;letter-spacing:.08em;font-size:11px}");
            sb.Append(".filter{padding:4px 8px;margin-top:6px;width:100%;background:#0b1421;border:1px solid #16324a;color:var(--text);border-radius:6px;outline:none}");
            sb.Append(".filter:focus{border-color:var(--accent)}");
            sb.Append(".row:hover{background:#0c1522} .author{color:#7dd3fc;font-weight:600}");
            sb.Append(".comment{white-space:pre-wrap;color:var(--text)}");
            sb.Append(".changed{margin-top:8px;display:flex;flex-wrap:wrap;gap:8px;max-height:160px;overflow:auto}");
            sb.Append(".chip{display:inline-flex;align-items:center;gap:6px;padding:6px 8px;border-radius:999px;background:var(--chipBg);border:1px solid var(--chipBorder);color:var(--muted);cursor:pointer}");
            sb.Append(".footer{padding:12px;text-align:center;border-top:1px solid var(--border)} .btn{display:inline-flex;align-items:center;gap:8px;padding:8px 12px;border-radius:8px;border:1px solid var(--border);background:#0b1623;color:var(--text);cursor:pointer} .btn:hover{background:#0d1828;border-color:var(--accent)} .btn[disabled]{opacity:.5;cursor:not-allowed}");
            // RIGHT PANEL: sticky title, actions, content scroll, history footer
            sb.Append(".viewer-title{position:sticky;top:0;z-index:3;background:var(--green);color:var(--greenText);padding:12px 16px;font-weight:600;border-bottom:2px solid var(--greenText)}");
            sb.Append(".viewer-actions{position:sticky;top:48px;z-index:2;background:#0d1622;border-bottom:1px solid var(--border);padding:8px 16px;display:flex;justify-content:space-between;align-items:center}");
            sb.Append(".viewer-nav{display:flex;gap:8px;align-items:center}");
            sb.Append(".toggle label{display:inline-flex;align-items:center;gap:8px;color:var(--muted)}");
            sb.Append(".content-scroll{overflow:auto}");
            sb.Append(".code{font-family:ui-monospace,Menlo,Consolas,monospace;white-space:pre;overflow:auto;padding:12px}");
            sb.Append(".diff .line{padding:2px 8px;border-left:4px solid transparent;border-bottom:1px dashed #112033}");
            sb.Append(".diff .add{background:var(--addBg);border-left-color:var(--addBorder)}");
            sb.Append(".diff .del{background:var(--delBg);border-left-color:var(--delBorder)}");
            sb.Append(".diff .mod{background:var(--modBg);border-left-color:var(--modBorder)}");
            sb.Append(".active-change{outline:2px solid var(--accent); outline-offset:-2px}");
            sb.Append(".overlay{position:fixed;inset:0;background:rgba(0,0,0,0.6);display:none;align-items:center;justify-content:center;z-index:1000}");
            sb.Append(".overlay .content{background:#0f1622;border:1px solid var(--border);border-radius:12px;max-width:95vw;max-height:90vh;overflow:auto}");
            sb.Append(".error{color:#f56565;padding:8px 12px;font-size:12px}");
            sb.Append("</style></head><body>");
            sb.Append("<div class='header'><div class='title'><i class='fa-solid fa-code-branch' style='color:var(--accent)'></i><span>Commitra</span><span class='svn-url'>" + HtmlEncode(svnUrl) + "</span></div></div>");

            sb.Append("<div class='layout'>");

            // LEFT PANEL
            sb.Append("<div class='panel left'>");
            sb.Append("<div id='commitError' class='error' style='display:none'></div>");
            sb.Append("<div style='overflow:auto'>");
            sb.Append("<table class='table'><thead class='thead'><tr>");
            sb.Append("<th class='th'>Revision<br/><input class='filter' id='fRev' placeholder='Filter...'></th>");
            sb.Append("<th class='th'>Date<br/><input class='filter' id='fDate' placeholder='Filter YYYY-MM-DD...'></th>");
            sb.Append("<th class='th'>Time<br/><input class='filter' id='fTime' placeholder='Filter 24h...'></th>");
            sb.Append("<th class='th'>Author<br/><input class='filter' id='fAuthor' placeholder='Filter...'></th>");
            sb.Append("<th class='th'>Comment<br/><input class='filter' id='fComment' placeholder='Filter...'></th>");
            sb.Append("</tr></thead><tbody id='commitBody'></tbody></table>");
            sb.Append("</div>");
            sb.Append("<div class='footer' style='display:flex;justify-content:space-between;align-items:center;padding:10px 12px'>");
            sb.Append("<label class='toggle'><input type='checkbox' id='toggleShowAll'/> <span>Show all files and paths</span></label>");
            sb.Append("<button id='showMore' class='btn'><i class='fa-solid fa-angles-down' style='color:var(--accent)'></i> Show More...</button>");
            sb.Append("</div>");
            sb.Append("</div>");

            // RIGHT PANEL
            sb.Append("<div class='panel right' style='display:grid;grid-template-rows:auto auto 1fr auto'>");
            sb.Append("<div id='viewerTitle' class='viewer-title'>Select a file to view</div>");
            sb.Append("<div class='viewer-actions'>");
            sb.Append("<div class='viewer-nav'>");
            sb.Append("<button id='prevChange' class='btn' title='Previous change'><i class='fa-solid fa-arrow-up' style='color:var(--accent)'></i></button>");
            sb.Append("<button id='nextChange' class='btn' title='Next change'><i class='fa-solid fa-arrow-down' style='color:var(--accent)'></i></button>");
            sb.Append("</div>");
            sb.Append("<div class='toggle'><label><input type='checkbox' id='toggleSideBySide'/> <span>Show diff (color-coded)</span></label></div>");
            sb.Append("<div><button id='compareSelected' class='btn'><i class='fa-solid fa-code-compare' style='color:var(--accent)'></i> Compare Selected</button></div>");
            sb.Append("</div>");
            sb.Append("<div id='fileContent' class='code content-scroll'></div>");
            sb.Append("<div style='border-top:1px solid var(--border)'>");
            sb.Append("<div id='fileHistoryError' class='error' style='display:none'></div>");
            sb.Append("<table class='table'><thead class='thead'><tr>");
            sb.Append("<th class='th'><input class='filter' id='fhSel' placeholder='Select'/></th>");
            sb.Append("<th class='th'>Revision<br/><input class='filter' id='fhRev' placeholder='Filter...'></th>");
            sb.Append("<th class='th'>Date<br/><input class='filter' id='fhDate' placeholder='YYYY-MM-DD'></th>");
            sb.Append("<th class='th'>Time<br/><input class='filter' id='fhTime' placeholder='24h'></th>");
            sb.Append("<th class='th'>Author<br/><input class='filter' id='fhAuthor' placeholder='Filter...'></th>");
            sb.Append("<th class='th'>Comment<br/><input class='filter' id='fhComment' placeholder='Filter...'></th>");
            sb.Append("</tr></thead><tbody id='fileHistoryBody'></tbody></table>");
            sb.Append("<div class='footer'><button id='fileHistoryMore' class='btn'><i class='fa-solid fa-angles-down' style='color:var(--accent)'></i> Show More...</button></div>");
            sb.Append("</div>");
            sb.Append("</div>");

            // Diff overlay
            sb.Append("<div class='overlay' id='diffOverlay'><div class='content'><div class='viewer-actions'><div style='font-weight:600'>Diff</div><button class='btn' id='closeOverlay'><i class='fa-solid fa-xmark'></i> Close</button></div><div id='overlayBody' class='code diff'></div></div></div>");

            // Scripts
            sb.Append("<script>");
            sb.Append("const commitBody=document.getElementById('commitBody');");
            sb.Append("const showMoreBtn=document.getElementById('showMore');");
            sb.Append("const commitError=document.getElementById('commitError');");
            sb.Append("const fileContent=document.getElementById('fileContent');");
            sb.Append("const viewerTitle=document.getElementById('viewerTitle');");
            sb.Append("const toggleSideBySide=document.getElementById('toggleSideBySide');");
            sb.Append("const toggleShowAll=document.getElementById('toggleShowAll');");
            sb.Append("const fileHistoryBody=document.getElementById('fileHistoryBody');");
            sb.Append("const fileHistoryMore=document.getElementById('fileHistoryMore');");
            sb.Append("const fileHistoryError=document.getElementById('fileHistoryError');");
            sb.Append("const diffOverlay=document.getElementById('diffOverlay');");
            sb.Append("const overlayBody=document.getElementById('overlayBody');");
            sb.Append("const closeOverlay=document.getElementById('closeOverlay');");
            sb.Append("const prevChange=document.getElementById('prevChange');");
            sb.Append("const nextChange=document.getElementById('nextChange');");
            sb.Append("let commitStartRev=null; let fileHistoryStartRev=null; let currentFilePath='', currentFileRev='';");
            sb.Append("let commitRows=[]; let fileHistoryRows=[];");
            sb.Append("window.commitData=[];");
            sb.Append("let changeNodes=[]; let changeIdx=-1; let lastFileText='';");

            sb.Append("function formatDate(dt){ const y=dt.getFullYear(); const m=String(dt.getMonth()+1).padStart(2,'0'); const d=String(dt.getDate()).padStart(2,'0'); return `${y}-${m}-${d}`; }");
            sb.Append("function formatTime(dt){ const hh=String(dt.getHours()).padStart(2,'0'); const mm=String(dt.getMinutes()).padStart(2,'0'); const ss=String(dt.getSeconds()).padStart(2,'0'); return `${hh}:${mm}:${ss}`; }");
            sb.Append("function matchesAllFilters(row, filters){ for(const [key,val] of Object.entries(filters)){ if(!val) continue; const cell=row.querySelector(`[data-col='${key}']`); const txt=(cell?.textContent||'').toLowerCase(); if(!txt.includes(val.toLowerCase())) return false; } return true; }");
            sb.Append("function languageFromPath(p){ const ext=(p||'').split('.').pop()?.toLowerCase()||''; switch(ext){ case 'cs': return 'language-csharp'; case 'java': return 'language-java'; case 'js': return 'language-javascript'; case 'ts': return 'language-typescript'; case 'json': return 'language-json'; case 'xml': case 'xaml': return 'language-xml'; case 'html': case 'htm': return 'language-xml'; case 'css': return 'language-css'; case 'sql': return 'language-sql'; case 'py': return 'language-python'; case 'cpp': case 'cc': case 'cxx': case 'hpp': case 'hh': case 'h': return 'language-cpp'; case 'c': return 'language-c'; case 'sh': case 'bash': return 'language-bash'; case 'yml': case 'yaml': return 'language-yaml'; case 'ps1': return 'language-powershell'; default: return 'language-plaintext'; } }");

            sb.Append("async function init(){ try { const hr=await fetch('/api/headrev'); const hjson=await hr.json(); if(hjson.error){ commitError.style.display='block'; commitError.textContent=hjson.error; return; } commitStartRev=hjson.headRev; await loadCommits(); attachFilterHandlers(); updateChangeNavState(); } catch(e){ commitError.style.display='block'; commitError.textContent=String(e); } }");

            sb.Append("async function loadCommits(){ try { const res=await fetch(`/api/log?startRev=${commitStartRev}&take=20`); const payload=await res.json(); if(payload.error){ commitError.style.display='block'; commitError.textContent=payload.error; return; } const items=(payload.items||payload); items.forEach(c=>{ appendCommitRow(c); window.commitData.push(c); }); if(payload.nextStartRev) commitStartRev=payload.nextStartRev; } catch(e){ commitError.style.display='block'; commitError.textContent=String(e); } }");

            sb.Append("function appendCommitRow(c){ const dt=new Date(c.dateUtc); const dateStr=formatDate(dt); const timeStr=formatTime(dt); const tr=document.createElement('tr'); tr.className='row'; tr.innerHTML=`<td class='td' data-col='rev'>${c.revision}</td><td class='td' data-col='date'>${dateStr}</td><td class='td' data-col='time'>${timeStr}</td><td class='td author' data-col='author'>${escapeHtml(c.author)}</td><td class='td' data-col='comment'><div class='comment'>${escapeHtml(c.message)}</div><div class='changed'>${renderChangedChips(c.changedPaths||[], c.revision)}</div></td>`; commitBody.appendChild(tr); commitRows.push(tr); }");

            sb.Append("function hasExtension(p){ const i=p.lastIndexOf('.'); if(i<=0 || i===p.length-1) return false; return true; }");
            sb.Append("function basename(p){ const s=p.replace(/\\\\/g,'/'); const idx=s.lastIndexOf('/'); return idx>=0 ? s.slice(idx+1) : s; }");
            sb.Append("function renderChangedChips(paths, rev){ const showAll=toggleShowAll.checked; return paths.filter(p=>{ if(showAll) return true; const base=basename(p.path||''); return hasExtension(base); }).map(p=>{ const base=basename(p.path||''); const label=showAll ? escapeHtml(p.path||'') : escapeHtml(base); return `<span class='chip' data-path='${escapeAttr(p.path||'')}' data-rev='${rev}' title='${escapeAttr(p.action||'')} ${escapeAttr(p.kind||'')}'><i class='fa-regular fa-file-lines' style='color:var(--accent)'></i>${label}</span>`; }).join(''); }");

            sb.Append("commitBody.addEventListener('click', (e)=>{ const chip=e.target.closest('.chip'); if(!chip) return; onFileChipClick(chip.dataset.path, chip.dataset.rev); });");
            sb.Append("toggleShowAll.addEventListener('change', ()=>{ commitRows.forEach((tr, idx)=>{ const changedDiv=tr.querySelector('.changed'); const rev=tr.querySelector(\"[data-col='rev']\")?.textContent||''; const cPaths=(window.commitData[idx]?.changedPaths)||[]; if(changedDiv){ changedDiv.innerHTML=renderChangedChips(cPaths, rev); } }); });");

            sb.Append("showMoreBtn.addEventListener('click',()=>loadCommits());");

            sb.Append("async function onFileChipClick(path,rev){ currentFilePath=path; currentFileRev=rev; viewerTitle.textContent=`${path} (r${rev})`; fileContent.textContent='Loading...'; try { const res=await fetch(`/api/file?path=${encodeURIComponent(path)}&rev=${encodeURIComponent(rev)}`); const data=await res.json(); if(data.error){ fileContent.textContent=data.error; return; } lastFileText = data.content || ''; await renderFileContent(lastFileText); fileHistoryBody.innerHTML=''; fileHistoryError.style.display='none'; fileHistoryStartRev=null; fileHistoryRows=[]; loadFileHistory(); } catch(e){ fileContent.textContent=String(e); } }");

            sb.Append("function renderDiffText(text){ const lines=text.split('\\n'); const html=lines.map(l=>{ if(l.startsWith('+')) return `<div class='line add'>${escapeHtml(l)}</div>`; if(l.startsWith('-')) return `<div class='line del'>${escapeHtml(l)}</div>`; if(l.startsWith('@@')) return `<div class='line mod'>${escapeHtml(l)}</div>`; return `<div class='line'>${escapeHtml(l)}</div>`; }).join(''); return html; }");

            sb.Append("function updateChangeNavState(){ const disabled = changeNodes.length===0; prevChange.disabled = disabled; nextChange.disabled = disabled; }");
            sb.Append("function highlightActiveChange(){ changeNodes.forEach(n=>n.classList.remove('active-change')); if(changeIdx>=0 && changeIdx<changeNodes.length){ const el=changeNodes[changeIdx]; el.classList.add('active-change'); const top=el.offsetTop; fileContent.scrollTo({top: Math.max(top-40,0), behavior:'smooth'}); } }");
            sb.Append("function collectChangeNodes(){ changeNodes = Array.from(fileContent.querySelectorAll('.line.add,.line.del,.line.mod')); changeIdx = changeNodes.length?0:-1; updateChangeNavState(); if(changeIdx>=0) highlightActiveChange(); }");
            sb.Append("prevChange.addEventListener('click',()=>{ if(changeNodes.length===0) return; changeIdx=(changeIdx-1+changeNodes.length)%changeNodes.length; highlightActiveChange(); });");
            sb.Append("nextChange.addEventListener('click',()=>{ if(changeNodes.length===0) return; changeIdx=(changeIdx+1)%changeNodes.length; highlightActiveChange(); });");

            sb.Append("toggleSideBySide.addEventListener('change', async ()=>{ await renderFileContent(lastFileText||''); });");

            // Normal view: syntax highlighted. Diff view: colored lines and navigation.
            sb.Append("async function renderFileContent(content){ const showDiff=toggleSideBySide.checked; if(!showDiff){ fileContent.className='code content-scroll'; const lang=languageFromPath(currentFilePath); fileContent.innerHTML=`<pre><code id='codeView' class='hljs ${lang}'>${escapeHtml(content)}</code></pre>`; try{ if(window.hljs){ window.hljs.highlightElement(document.getElementById('codeView')); } }catch{} changeNodes=[]; changeIdx=-1; updateChangeNavState(); return; } fileContent.className='code content-scroll diff'; fileContent.textContent='Loading diff...'; try{ const res=await fetch(`/api/diff?path=${encodeURIComponent(currentFilePath)}&rev1=${encodeURIComponent(currentFileRev)}`); const data=await res.json(); const text=data.error ? data.error : (data.diff||''); const html=renderDiffText(text); fileContent.innerHTML=html; collectChangeNodes(); } catch(e){ fileContent.textContent=String(e); changeNodes=[]; changeIdx=-1; updateChangeNavState(); } }");

            sb.Append("async function loadFileHistory(){ if(!currentFilePath) return; try { if(!fileHistoryStartRev){ const hr=await fetch(`/api/headrev?path=${encodeURIComponent(currentFilePath)}`); const hj=await hr.json(); if(hj.error){ fileHistoryError.style.display='block'; fileHistoryError.textContent=hj.error; return; } fileHistoryStartRev=hj.headRev; } const res=await fetch(`/api/filelog?path=${encodeURIComponent(currentFilePath)}&startRev=${fileHistoryStartRev}&take=20`); const items=await res.json(); if(items.error){ fileHistoryError.style.display='block'; fileHistoryError.textContent=items.error; return; } (items.items||items).forEach(c=>appendFileHistoryRow(c)); if(items.nextStartRev) fileHistoryStartRev=items.nextStartRev; } catch(e){ fileHistoryError.style.display='block'; fileHistoryError.textContent=String(e); } }");

            sb.Append("function appendFileHistoryRow(c){ const dt=new Date(c.dateUtc); const dateStr=formatDate(dt); const timeStr=formatTime(dt); const tr=document.createElement('tr'); tr.className='row'; tr.innerHTML=`<td class='td' data-col='sel'><input type='checkbox' class='revChk' data-rev='${c.revision}'/></td><td class='td' data-col='rev'>${c.revision}</td><td class='td' data-col='date'>${dateStr}</td><td class='td' data-col='time'>${timeStr}</td><td class='td author' data-col='author'>${escapeHtml(c.author)}</td><td class='td' data-col='comment'><div class='comment'>${escapeHtml(c.message)}</div></td>`; fileHistoryBody.appendChild(tr); fileHistoryRows.push(tr); }");
            sb.Append("fileHistoryMore.addEventListener('click',()=>loadFileHistory());");

            sb.Append("document.getElementById('compareSelected').addEventListener('click', async ()=>{ const chks=[...document.querySelectorAll('.revChk:checked')]; if(chks.length!==2){ alert('Select exactly two revisions.'); return; } const rev1=chks[0].dataset.rev; const rev2=chks[1].dataset.rev; try { const res=await fetch(`/api/diff?path=${encodeURIComponent(currentFilePath)}&rev1=${encodeURIComponent(rev1)}&rev2=${encodeURIComponent(rev2)}`); const data=await res.json(); if(data.error){ overlayBody.textContent=data.error; } else { overlayBody.innerHTML=renderDiffText(data.diff||''); } diffOverlay.style.display='flex'; } catch(e){ overlayBody.textContent=String(e); diffOverlay.style.display='flex'; } });");
            sb.Append("closeOverlay.addEventListener('click',()=>{ diffOverlay.style.display='none'; overlayBody.textContent=''; });");

            sb.Append("function attachFilterHandlers(){ const filters=[['fRev','rev'],['fDate','date'],['fTime','time'],['fAuthor','author'],['fComment','comment']]; filters.forEach(([id,col])=>{ const el=document.getElementById(id); el.addEventListener('input',()=>applyCommitFilters()); el.dataset.col=col; }); const fh=[['fhRev','rev'],['fhDate','date'],['fhTime','time'],['fhAuthor','author'],['fhComment','comment']]; fh.forEach(([id,col])=>{ const el=document.getElementById(id); el.addEventListener('input',()=>applyFileHistoryFilters()); el.dataset.col=col; }); }");
            sb.Append("function collectFilters(prefixIds){ const obj={}; prefixIds.forEach(([id,col])=>{ const el=document.getElementById(id); obj[col]=el.value||''; }); return obj; }");
            sb.Append("function applyCommitFilters(){ const f=[['fRev','rev'],['fDate','date'],['fTime','time'],['fAuthor','author'],['fComment','comment']]; const filters=collectFilters(f); commitRows.forEach(r=>{ r.style.display=matchesAllFilters(r,filters)?'':'none'; }); }");
            sb.Append("function applyFileHistoryFilters(){ const f=[['fhRev','rev'],['fhDate','date'],['fhTime','time'],['fhAuthor','author'],['fhComment','comment']]; const filters=collectFilters(f); fileHistoryRows.forEach(r=>{ r.style.display=matchesAllFilters(r,filters)?'':'none'; }); }");

            sb.Append("function escapeHtml(s){ return (s||'').replace(/[&<>]/g, c=> ({'&':'&amp;','<':'&lt;','>':'&gt;'}[c]) ); }");
            sb.Append("function escapeAttr(s){ return escapeHtml(s).replace(/\"/g,'&quot;').replace(/'/g,'&#39;'); }");

            sb.Append("init();");
            sb.Append("</script>");

            sb.Append("</div></body></html>");
            return sb.ToString();
        }

        private static string HtmlEncode(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return WebUtility.HtmlEncode(s);
        }

        private static string BuildJsonWithPaging(List<SvnCommit> commits, string nextStartRev)
        {
            var sb = new StringBuilder();
            sb.Append("{\"items\":[");
            for (int i = 0; i < commits.Count; i++)
            {
                var c = commits[i];
                sb.Append("{");
                sb.Append("\"revision\":\"").Append(JsonEscape(c.Revision)).Append("\",");
                sb.Append("\"author\":\"").Append(JsonEscape(c.Author)).Append("\",");
                sb.Append("\"message\":\"").Append(JsonEscape(c.Message)).Append("\",");
                sb.Append("\"dateUtc\":\"").Append(c.Date.ToUniversalTime().ToString("o")).Append("\",");
                sb.Append("\"changedPaths\":[");
                if (c.ChangedPaths != null)
                {
                    for (int j = 0; j < c.ChangedPaths.Count; j++)
                    {
                        var p = c.ChangedPaths[j];
                        sb.Append("{\"path\":\"").Append(JsonEscape(p.Path)).Append("\",\"action\":\"").Append(JsonEscape(p.Action)).Append("\",\"kind\":\"").Append(JsonEscape(p.Kind)).Append("\"}");
                        if (j < c.ChangedPaths.Count - 1) sb.Append(",");
                    }
                }
                sb.Append("]}");
                if (i < commits.Count - 1) sb.Append(",");
            }
            sb.Append("],\"nextStartRev\":\"").Append(JsonEscape(nextStartRev)).Append("\"}");
            return sb.ToString();
        }

        private static string JsonEscape(string s)
        {
            if (s == null) return "";
            var sb = new StringBuilder(s.Length + 16);
            foreach (var ch in s)
            {
                switch (ch)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '\"': sb.Append("\\\""); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < 32) sb.Append("\\u").Append(((int)ch).ToString("x4"));
                        else sb.Append(ch);
                        break;
                }
            }
            return sb.ToString();
        }

        private sealed class SvnCommit
        {
            public string Revision { get; set; } = "";
            public DateTime Date { get; set; }
            public string Author { get; set; } = string.Empty;
            public string Message { get; set; } = string.Empty;
            public List<SvnChangedPath>? ChangedPaths { get; set; }
        }

        private sealed class SvnChangedPath
        {
            public string Path { get; set; } = "";
            public string Action { get; set; } = "";
            public string Kind { get; set; } = "";
        }
    }
}