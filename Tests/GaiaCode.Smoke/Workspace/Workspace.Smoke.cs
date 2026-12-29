using GaiaCode.Models;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Gaia.Sdk.Code;
using GaiaCode.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    // Test-only peer. Listen on an ephemeral loopback port and never execute commands or write a checkout.
    private sealed partial class ToolsFixture : IDisposable
    {
        private readonly TcpListener listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource stop = new(TimeSpan.FromSeconds(55));
        private readonly CodeSession task = new("demo", "Improve the calendar layout", "Calendar", "gaia/demo",
            "Managed", "Review", "review", 3, DateTimeOffset.UtcNow, "Updated the narrow layout and its tests.",
            new("e85d7204e1a3", "diff --git a/src/main.js b/src/main.js\n--- a/src/main.js\n+++ b/src/main.js\n@@ -1 +1 @@\n-const gap = 4;\n+const gap = 8;",
                false, [new("Layout", "passed", "12 passed")], [new("src/main.js", "M")], "cffa0206a628"), "managed")
        {
            CommitRevision = "e85d7204e1a3",
            CommitSha = "e85d7204e1a3",
            Checkpoints = ["82fcaf33cee7"]
        };
        private readonly CodeExtension extension = new("layout", "managed", "Calendar · Phone layout", "tools@fixture", "capture phone", "pinned");
        public int Saves { get; private set; }
        public int Extensions { get; private set; }

        public Uri Start()
        {
            listener.Start();
            _ = ServeAsync(stop.Token);
            return new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/api/v1");
        }
        public void Dispose()
        {
            stop.Cancel();
            listener.Stop();
            stop.Dispose();
        }
        private async Task ServeAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    using var client = await listener.AcceptTcpClientAsync(token);
                    using var stream = client.GetStream();
                    using var reader = new StreamReader(stream, Encoding.ASCII);
                    if (await reader.ReadLineAsync(token) is not string firstLine)
                        continue;
                    var request = firstLine.Split(' ');
                    var route = request[1];
                    bool authenticated = false;
                    int length = 0;
                    var chunked = false;
                    while (await reader.ReadLineAsync(token) is { Length: > 0 } header)
                    {
                        if (header.Equals("Authorization: Bearer fixture", StringComparison.OrdinalIgnoreCase)) authenticated = true;
                        if (header.Equals("Transfer-Encoding: chunked", StringComparison.OrdinalIgnoreCase)) chunked = true;
                        if (header.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                            length = int.Parse(header.Split(':')[1]);
                    }
                    var content = new StringBuilder();
                    // Allow one PCM frame or a single attachment chunk, including JSON escaping.
                    int maximum = route switch
                    {
                        "/api/v1/code/attachments" when WithMedia => 512 * 1024,
                        "/api/v1/code/voice/exchange" when Endurance != null => 96 * 1024,
                        _ => 8192
                    };
                    do
                    {
                        if (chunked) length = Convert.ToInt32(await reader.ReadLineAsync(token), 16);
                        if (length == 0) break;
                        if (length > maximum - content.Length) throw new InvalidDataException();
                        var block = new char[length];
                        await reader.ReadBlockAsync(block, token);
                        content.Append(block);
                        if (chunked) await reader.ReadLineAsync(token);
                    } while (chunked);
                    using var payload = JsonDocument.Parse(content.Length > 0 ? content.ToString() : "{}");
                    if (WithTools && route.EndsWith("/renew", StringComparison.Ordinal)) Ensure(request[0] == "POST" && authenticated);
                    if (WithTools && route.Contains("/activity/", StringComparison.Ordinal)) Ensure(request[0] == "GET" && authenticated);
                    object reply;
                    var status = "200 OK";
                    if (WithMedia && route.Contains("/attachments", StringComparison.Ordinal))
                    {
                        Ensure(authenticated);
                        if (request[0] == "GET" && Preparing > 0)
                        {
                            Preparing--;
                            status = "409 Conflict";
                            reply = new { message = "Attachment is still being prepared" };
                        }
                        else reply = MediaReply(route, payload.RootElement);
                    }
                    else if (Endurance != null && route == "/api/v1/code/voice/exchange")
                    {
                        Ensure(authenticated && request[0] == "POST");
                        (reply, status) = await Endurance.ExchangeAsync(payload.RootElement, token);
                    }
                    else if (FailPageOnce && route.StartsWith("/api/v1/code/sessions/demo/history?", StringComparison.Ordinal))
                    {
                        Ensure(authenticated && request[0] == "GET");
                        FailPageOnce = false;
                        status = "503 Service Unavailable";
                        reply = new { message = "History interrupted." };
                    }
                    else if (FailOlderMessagesOnce && route.StartsWith("/api/v1/code/voice/history?", StringComparison.Ordinal) &&
                        route.Contains("&before=prior", StringComparison.Ordinal))
                    {
                        Ensure(authenticated && request[0] == "GET");
                        FailOlderMessagesOnce = false;
                        status = "503 Service Unavailable";
                        reply = new { message = "Call history interrupted." };
                    }
                    else if (DisabledSpeech && route.StartsWith("/api/v1/code/voice/history?", StringComparison.Ordinal))
                    {
                        status = "404 Not Found";
                        reply = new { message = "Code speech is disabled on this server." };
                    }
                    else if (StopCase != null && route == "/api/v1/code/sessions/demo/stop")
                    {
                        Ensure(authenticated && request[0] == "POST");
                        (reply, status) = StopResponse(payload.RootElement);
                    }
                    else if (RejectFirstBrowser && route == "/api/v1/code/sessions/demo/browser" &&
                        payload.RootElement.GetProperty("op").GetString() == "open")
                    {
                        Ensure(authenticated && request[0] == "POST");
                        RejectFirstBrowser = false;
                        reply = new { message = "Workspace launch unavailable." };
                        status = "503 Service Unavailable";
                    }
                    else if (FailStatusRead && route == "/api/v1/code/sessions/demo")
                    {
                        Ensure(authenticated && request[0] == "GET");
                        FailStatusRead = false;
                        reply = new { message = "Reconnect to read status." };
                        status = "503 Service Unavailable";
                    }
                    else reply = Respond(route, payload.RootElement);
                    if (route.EndsWith("/approval", StringComparison.Ordinal))
                    {
                        Ensure(authenticated && request[0] == "POST");
                        if (Conflict)
                        {
                            Conflict = false;
                            status = "409 Conflict";
                            reply = new { message = "A newer request is pending." };
                        }
                    }
                    if (WithQuestions && route.EndsWith("/answer", StringComparison.Ordinal) && LoseAnswerReceipt)
                    {
                        LoseAnswerReceipt = false;
                        status = "503 Service Unavailable";
                        reply = new { message = "The answer was saved but the receipt was lost." };
                    }
                    if (WithSteering && route.EndsWith("/steer", StringComparison.Ordinal) && HoldSteeringReceipt is { } held)
                    {
                        HoldSteeringReceipt = null;
                        await held.Task.WaitAsync(token);
                        continue;
                    }
                    if (WithSteering && route.EndsWith("/steer", StringComparison.Ordinal) && LoseSteeringReceipt)
                    {
                        LoseSteeringReceipt = false;
                        status = "503 Service Unavailable";
                        reply = new { message = "The guidance was saved but the receipt was lost." };
                    }
                    if (route.EndsWith("/shell", StringComparison.Ordinal) && RejectAfter != null &&
                        payload.RootElement.TryGetProperty("action", out var action) && action.GetString() == RejectAfter)
                    {
                        // The debugger advanced its sequence, then the acknowledgement failed.
                        RejectAfter = null;
                        status = "503 Service Unavailable";
                        reply = new { message = "No response from the guest." };
                    }
                    byte[] body = JsonSerializer.SerializeToUtf8Bytes(reply, JsonSerializerOptions.Web);
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(
                        $"HTTP/1.1 {status}\r\nConnection: close\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\n\r\n"), token);
                    await stream.WriteAsync(body, token);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
                catch (IOException error) when (error.InnerException is SocketException)
                {
                    // Switching tasks cancels in-flight reads. Keep serving the next request.
                }
            }
        }

        private object Respond(string route, JsonElement payload)
        {
            var endpoint = route.Split('?')[0].Split('/')[^1];
            if (Scale && endpoint == "history")
                return HistoryResponse(route);

            if (WithVoice && (route.StartsWith("/api/v1/code/voice/", StringComparison.Ordinal) ||
                route.StartsWith("/api/v1/code/speech", StringComparison.Ordinal)))
                return SpeechReply(endpoint, payload);
            switch (endpoint)
            {
                case "browser" when WithBrowser: return BrowserResponse(payload);
                case "speech": return new CodeSpeechCatalog([], []);
                case "history": return new { messages = Array.Empty<CodeVoiceMessage>() };
                case "calendar" or "layout" when WithAgents: return AgentResponse(endpoint, route);
                case "exchange" when WithTools: return new { token = "fixture", expiresAt = DateTimeOffset.UtcNow.AddSeconds(4), renewable = true };
                case "exchange" when WithEffort: return new { token = "fixture", expiresAt = DateTimeOffset.UtcNow.AddHours(1), renewable = true };
                case "exchange": return new { token = "fixture", expiresAt = DateTimeOffset.UtcNow.AddMinutes(10) };
                case "renew" when WithTools || WithEffort:
                    Ensure(!payload.EnumerateObject().Any());
                    Renewals++;
                    return new { expiresAt = DateTimeOffset.UtcNow.AddHours(1), renewable = false };
                case EditId or CheckId when WithTools:
                    Ensure(route == "/api/v1/code/sessions/demo/activity/" + endpoint);
                    DetailReads++;
                    return endpoint == EditId ? new CodeRunDetail(false, Patch: CapturedPatch) :
                        new CodeRunDetail(true, Output: CapturedOutput);
                case "capabilities":
                    return new CodeCapabilities(true, 1, true, true,
                    [new("managed", "Calendar", "main", "Managed", Shell: true, Interactive: true)
                    {
                        AgentDebug = true,
                        AutoApproveTools = WithEffort ? ["code_workspace", "workspace_debug_start"] : null
                    }],
                    Interactive: true, ReviewScopes: true, Projects: WithQuestions)
                    {
                        BrowserSessions = WithBrowser,
                        DelegationModes = WithAgents ? ["standard", "team"] : null,
                        AgentEdits = WithAgents,
                        MediaInputs = WithMedia ? new()
                        {
                            ["Review"] = ["image", "audio", "video"],
                            ["Compact"] = ["image"]
                        } : null,
                        Model = WithQuestions ? "Calendar QA" : "Review",
                        Models = WithQuestions switch
                        {
                            true => ["Calendar QA"],
                            _ when WithTools || WithEffort || WithVoice => ["Review", "Compact", "Basic"],
                            _ => null
                        },
                        TurnModels = WithTools || WithQuestions || WithEffort,
                        DraftScope = WithEffort || WithQuestions ? new string('b', 64) : null,
                        ReasoningEfforts = WithTools || WithQuestions || WithEffort ? new()
                        {
                            ["Calendar QA"] = ["medium", "high", "xhigh"],
                            ["Review"] = ["low", "medium", "high", "xhigh"],
                            ["Compact"] = ["none", "low"]
                        } : null,
                        Questions = WithQuestions || WithVoice,
                        GroupedQuestions = WithQuestions || WithVoice,
                        Steering = WithSteering,
                        ToolApprovals = WithApprovals,
                        SessionPermissions = WithEffort,
                        RenameSessions = WithQuestions,
                        Archive = WithQuestions,
                        Ranges = true,
                        MergePreview = true,
                        Rebase = true,
                        Extensions = [extension]
                    };
                case "sessions" or "turns" or "queue" when WithMedia && payload.TryGetProperty("prompt", out _):
                    return MediaTurn(endpoint, payload);
                case "sessions" or "turns" when WithEffort && payload.TryGetProperty("prompt", out _):
                    return SubmitReasoning(payload, endpoint);
                case "sessions": return new CodeSessionList([CurrentSession]);
                case "demo": return CurrentSession;
                case "steer" when WithSteering: return SteeringReply(payload);
                case "approval" when WithApprovals: return ApprovalReply(payload);
                case "permissions" when WithEffort: return RevokeReply(payload);
                case "projects" when WithQuestions: return ProjectsReply(payload);
                case "rename" when WithQuestions: return RenameReply(payload);
                case "answer" when WithQuestions || WithVoice: return AnswerReply(payload);
                case "queue" when WithQuestions: return QueueReply(payload);
                case "stop" when WithQuestions: return StopReply(payload);
                case "tree": return new CodeTree(["src/main.js"]);
                case "diff": return task.Review!;
                case "file" when route.Contains("&merge=target"):
                    return new CodeMergePreview("src/main.js", "blob", "const gap = 4;", "const gap = 8;",
                        "const gap = 12;", "<<<<<<< Current\nconst gap = 8;\n=======\nconst gap = 12;\n>>>>>>> Incoming", 1, "source-tip");
                case "file" when payload.TryGetProperty("mergeRevision", out var tip):
                    if (tip.GetString() == "source-tip" && payload.GetProperty("content").GetString() == "const gap = 10;") Saves++;
                    return task with { Version = 4 };
                case "file":
                    var query = route.Split("?path=", 2);
                    var path = query.Length == 2 ? Uri.UnescapeDataString(query[1]) : "src/main.js";
                    return new CodeFile(path, Saves == 0 ? "const gap = 8;" : "const gap = 10;", "blob");

                case "terminal":
                    if (payload.GetProperty("extensionRevision").GetString() == extension.Revision) Extensions++;
                    return new CodeCommandResult("""
                        {"url":"file:///work/calendar/index.html","title":"Calendar","viewport":"phone","width":390,"content":422,"missingAlt":2}
                        """, 1, task with { Version = 4 });
                case "shell":
                    return ShellReply(payload);

                case "rebase":
                    return RebaseReply(payload);

                default: return new { };
            }
        }
    }

    internal async Task VerifyManagedReadAsync(string pair)
    {
        var endpoint = new Uri(Environment.GetEnvironmentVariable("GAIA_SMOKE_API")!);
        var id = Environment.GetEnvironmentVariable("GAIA_SMOKE_ID")!;
        var path = Environment.GetEnvironmentVariable("GAIA_SMOKE_FILE")!;
        Ensure(endpoint.IsLoopback);
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1380, 920));
        AppWindow.Show(false);
        await GuardedAsync(() => ConnectAsync(endpoint, pair));
        timer.Stop();
        try
        {
            if (detail?.Id != id) await OpenAsync(id);
            Ensure(OffersRange && access!.AvailableExtensions(detail).Length > 0);
            await GuardedAsync(async () =>
            {
                Scope.SelectedIndex = ReviewViewModel.Scopes.Length;
                await ReadScopeAsync("range");
            });
            Ensure(review.Scope == "range" && review.Revision == detail!.Review!.Revision);
            var current = await connection!.ReadAsync(id, path);
            var preview = await connection.Sessions.PreviewMergeAsync(access!, detail!, current);
            Ensure(preview.Conflicts > 0 && MergeResolution.HasMarkers(preview.Merged) && !dirty && mergeDraft == null);
        }
        finally { await DisconnectAsync(); }
    }

    private static async Task<byte[]> SampleJpegAsync(byte red)
    {
        using var buffer = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, buffer);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, 1, 1, 96, 96, new byte[] { 32, 110, red, 255 });
        await encoder.FlushAsync();
        buffer.Seek(0);
        using var reader = new DataReader(buffer.GetInputStreamAt(0));
        await reader.LoadAsync((uint)buffer.Size);
        var bytes = new byte[buffer.Size];
        reader.ReadBytes(bytes);
        return bytes;
    }

    private async Task VerifyJpegAsync(CodeCommandResult sample)
    {
        var bytes = await SampleJpegAsync(172);
        static string Evidence(string jpeg) => JsonSerializer.Serialize(new
        {
            title = "Fixture",
            viewport = "desktop",
            width = 1024,
            content = 1024,
            missingAlt = 0,
            url = "file:///work/index.html",
            jpeg
        });
        var result = await ExtensionReportAsync(sample with { Output = Evidence(Convert.ToBase64String(bytes)) }, "snapshot");
        Ensure(result.Children.OfType<Image>().Single().Source != null);
        var bad = await ExtensionReportAsync(sample with { Output = Evidence("/9j/AAH/2Q==") }, "snapshot");
        Ensure(!bad.Children.OfType<Image>().Any());

        var tagged = detail! with
        {
            Version = detail.Version + 1,
            DebugEvidence = [new("Before", "changed", Convert.ToBase64String(bytes))]
        };
        // Switch tasks while a malformed capture is decoding, then reopen the original task.
        // The stale continuation must not append its remaining cards into the new generation.
        var staleCapture = RenderEvidenceAsync(tagged with
        {
            DebugEvidence = [new("Bad frame", "changed", "/9j/AAH/2Q=="), new("Stale frame", "changed", Convert.ToBase64String(bytes))]
        });
        var cleared = RenderEvidenceAsync(detail);
        var currentCapture = RenderEvidenceAsync(tagged);
        await Task.WhenAll(staleCapture, cleared, currentCapture);

        var image = DebugEvidence.Children.OfType<StackPanel>().Single().Children.OfType<Image>().Single();
        Ensure(image.Source != null && DebugEvidence.Visibility == Visibility.Visible);
        await RenderEvidenceAsync(detail);
        Ensure(DebugEvidence.Children.Count == 0 && DebugEvidence.Visibility == Visibility.Collapsed);
    }

    internal async Task VerifyToolsAsync()
    {
        using var fixture = new ToolsFixture();
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1380, 920));
        AppWindow.Show(false);
        await GuardedAsync(() => ConnectAsync(fixture.Start(), "fixture"));
        timer.Stop();
        Ensure(OffersRange && detail != null && access != null);
        var initial = detail!;
        var original = access!;
        var committed = initial with { Destination = "fixture" };
        access = original with { Actions = ["push", "commit", "draft"] };
        Accept(committed);
        Ensure(Commit.Visibility == Visibility.Collapsed && Push.Visibility == Visibility.Visible);
        Accept(committed with { Github = true });
        Ensure(Commit.Visibility == Visibility.Collapsed && Push.Visibility == Visibility.Collapsed);
        Accept(committed with { CommitRevision = "older" });
        Ensure(Push.Visibility == Visibility.Collapsed);
        access = original;
        Accept(initial);
        Ensure(AgentDebug.Visibility == Visibility.Visible && AgentDebug.IsChecked == false);
        AgentDebug.IsChecked = true;
        await GuardedAsync(async () =>
        {
            Scope.SelectedIndex = ReviewViewModel.Scopes.Length;
            await ReadScopeAsync("range");
        });
        Ensure(review.Scope == "range" && review.Revision == detail!.Review!.Revision);
        await CaptureAsync("workspace-range", ElementTheme.Light);
        Ensure(Grid.GetRow(Changes) == 0 && Grid.GetRow(CompareRange) == 0);
        var rangeSize = AppWindow.ClientSize;
        var rangeScale = Frame.XamlRoot.RasterizationScale;
        AppWindow.ResizeClient(new((int)(375 * rangeScale), (int)(650 * rangeScale)));
        await CaptureAsync("workspace-range-narrow", ElementTheme.Dark);
        Ensure(Grid.GetRow(Changes) == 1 && Grid.GetRow(CompareRange) == 1);
        Ensure(RangeFrom.ActualWidth >= 150 && RangeTo.ActualWidth >= 150);
        Ensure(CompareRange.ActualWidth > 300 && Patch.ActualHeight > 100);
        AppWindow.ResizeClient(rangeSize);
        await Task.Delay(200);

        await GuardedAsync(async () =>
        {
            View.SelectedItem = FilesTab;
            DisplayPanel();
            await ReadFileAsync("src/main.js");
        });
        var preview = await connection!.Sessions.PreviewMergeAsync(access, detail!, opened!);
        var choice = "";
        var dialog = MergeDialog(preview, value => choice = value);
        var open = dialog.ShowAsync();
        await CaptureAsync("workspace-merge", ElementTheme.Dark, dialog);
        dialog.Hide();
        await open;
        Ensure(choice == preview.Merged && fixture.Saves == 0);
        UseMergeDraft(preview, choice);
        Ensure(dirty && !Save.IsEnabled);
        Source.Text = "const gap = 10;";
        MeasureEdit();
        Ensure(Save.IsEnabled && fixture.Saves == 0);
        await GuardedAsync(SaveFileAsync);
        Ensure(!dirty && fixture.Saves == 1 && AgentDebug.IsChecked == false);
        View.SelectedItem = TerminalTab;
        DisplayPanel();
        var extension = access.AvailableExtensions(detail).Single();
        var result = await connection.Sessions.RunExtensionAsync(access, detail!, Guid.NewGuid(), extension);
        Ensure(fixture.Extensions == 1 && WorkspaceExtensions.Visibility == Visibility.Visible);
        var report = await ExtensionReportAsync(result, detail!.Review!.Revision);
        var receipt = ReadDialog(extension.Name, report);
        open = receipt.ShowAsync();
        await CaptureAsync("workspace-evidence", ElementTheme.Light, receipt);
        receipt.Hide();
        await open;
        Ensure(report.Children.Count >= 4);
        await VerifyJpegAsync(result);
        await VerifyRebaseAsync(fixture);
        await VerifyDebuggerAsync(fixture);
        await DisconnectAsync();
    }
}
