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
    private const string FixtureScript = "src/main.js";
    private const string FixtureToken = "fixture";
    private const string RangeScope = "range";

    // Test-only peer. Listen on an ephemeral loopback port and never execute commands or write a checkout.
    private sealed partial class ToolsFixture : IDisposable
    {
        private const string SessionsPath = "/api/v1/code/sessions";
        private const string ReviewModel = "Review";
        private const string Success = "200 OK";
        private const string ServiceUnavailable = "503 Service Unavailable";
        private const string VoiceExchangeRoute = "/api/v1/code/voice/exchange";
        private const string VoiceHistoryRoute = "/api/v1/code/voice/history?";

        public bool LegacyArchive { get; init; }
        public int ArchiveRequests { get; private set; }

        private readonly TcpListener listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource stop = new(TimeSpan.FromSeconds(55));
        private readonly CodeSession task = new("demo", "Improve the calendar layout", "Calendar", "gaia/demo",
            "Managed", ReviewModel, "review", 3, DateTimeOffset.UtcNow, "Updated the narrow layout and its tests.",
            new("e85d7204e1a3", "diff --git a/src/main.js b/src/main.js\n--- a/src/main.js\n+++ b/src/main.js\n@@ -1 +1 @@\n-const gap = 4;\n+const gap = 8;",
                false, [new("Layout", "passed", "12 passed")], [new(FixtureScript, "M")], "cffa0206a628"), "managed")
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
                    await HandleClientAsync(stream, token);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
                catch (IOException error) when (error.InnerException is SocketException)
                {
                    // Switching tasks cancels in-flight reads. Keep serving the next request.
                }
            }
        }

        private async Task HandleClientAsync(NetworkStream stream, CancellationToken token)
        {
            using var reader = new StreamReader(stream, Encoding.ASCII);
            if (await reader.ReadLineAsync(token) is not string firstLine) return;
            var request = firstLine.Split(' ');
            var route = request[1];
            var (authenticated, length, chunked) = await ReadHeadersAsync(reader, token);
            using var payload = await ReadPayloadAsync(reader, route, length, chunked, token);
            var response = await RespondAsync(request[0], route, authenticated, payload.RootElement, token);
            var receipt = await ApplyReceiptAsync(request[0], route, authenticated, payload.RootElement, response, token);
            if (receipt is { } confirmed)
                await WriteReplyAsync(stream, confirmed.Body, confirmed.Status, token);
        }

        private static async Task<(bool Authenticated, int Length, bool Chunked)> ReadHeadersAsync(
            StreamReader reader, CancellationToken token)
        {
            bool authenticated = false;
            int length = 0;
            var chunked = false;
            while (await reader.ReadLineAsync(token) is { Length: > 0 } header)
            {
                if (header.Equals("Authorization: Bearer " + FixtureToken, StringComparison.OrdinalIgnoreCase)) authenticated = true;
                if (header.Equals("Transfer-Encoding: chunked", StringComparison.OrdinalIgnoreCase)) chunked = true;
                if (header.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                    length = int.Parse(header.Split(':')[1]);
            }
            return (authenticated, length, chunked);
        }

        private async Task<JsonDocument> ReadPayloadAsync(StreamReader reader, string route, int length, bool chunked,
            CancellationToken token)
        {
            var content = new StringBuilder();
            // Allow one PCM frame or a single attachment chunk, including JSON escaping.
            int maximum = route switch
            {
                "/api/v1/code/attachments" when WithMedia => 512 * 1024,
                VoiceExchangeRoute when Endurance != null => 96 * 1024,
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
            return JsonDocument.Parse(content.Length > 0 ? content.ToString() : "{}");
        }

        private (object Body, string Status)? TryDeviceResponse(string route, bool authenticated, JsonElement payload)
        {
            if (route.StartsWith("/api/v1/code/devices/", StringComparison.Ordinal))
                return DeviceResponse(route.Split('/')[^1], authenticated, payload);
            if (route.EndsWith("/logout", StringComparison.Ordinal)) Logouts++;
            return null;
        }

        private static void VerifyToolsRequest(bool withTools, string method, string route, bool authenticated)
        {
            if (!withTools) return;
            if (route.EndsWith("/renew", StringComparison.Ordinal)) Ensure(method == "POST" && authenticated);
            if (route.Contains("/activity/", StringComparison.Ordinal)) Ensure(method == "GET" && authenticated);
        }

        private async Task<(object Body, string Status)> RespondAsync(string method, string route, bool authenticated,
            JsonElement payload, CancellationToken token)
        {
            if (DeviceMode && TryDeviceResponse(route, authenticated, payload) is { } device)
                return device;
            if (LocalRetry != null && route.StartsWith(SessionsPath + "/local-retry/", StringComparison.Ordinal))
                return LocalRetryResponse(method, route, authenticated, payload);
            VerifyToolsRequest(WithTools, method, route, authenticated);
            if (WithMedia && route.Contains("/attachments", StringComparison.Ordinal))
            {
                Ensure(authenticated);
                if (method == "GET" && Preparing > 0)
                {
                    Preparing--;
                    return (new { message = "Attachment is still being prepared" }, "409 Conflict");
                }
                return (MediaReply(route, payload), Success);
            }
            if (Endurance != null && route == VoiceExchangeRoute)
            {
                Ensure(authenticated && method == "POST");
                return await Endurance.ExchangeAsync(payload, token);
            }
            return SessionResponse(method, route, authenticated, payload);
        }

        private (object Body, string Status)? PublicationResponse(string method, string route, bool authenticated, JsonElement payload)
        {
            if (Publication != null && method == "GET" && route == "/api/v1/code/sessions/id/freshness")
            {
                Ensure(authenticated);
                return (new { current = false, version = 11 }, Success);
            }
            if (route == "/api/v1/code/targets/studio/branches")
            {
                Ensure(method == "GET" && authenticated);
                return (new CodeBranches("main", ["main", "develop", "feature/reviews", "release/next", "release/stable",
                    "mobile", .. Enumerable.Range(1, 250).Select(i => $"feature/calendar-{i:D3}")], false), Success);
            }
            if (route == "/api/v1/code/targets/primary/branches")
                return (new { }, "404 Not Found");
            if (route == "/api/v1/code/repositories/status?target=studio&baseBranch=release%2Fnext")
            {
                Ensure(method == "GET" && authenticated);
                return (new CodeRepositoryStatus(new string('a', 40), 0, [], true), Success);
            }
            if (Publication != null && method == "GET" && route == "/api/v1/code/sessions/child")
            {
                Ensure(authenticated);
                return (Publication with { Id = "child", Title = "Child session" }, Success);
            }
            if (Publication != null && method == "POST" && route.StartsWith(SessionsPath, StringComparison.Ordinal))
            {
                Ensure(authenticated);
                return (PublicationReply(route, payload), Success);
            }
            return null;
        }

        private (object Body, string Status) SessionResponse(string method, string route, bool authenticated, JsonElement payload)
        {
            if (WithImports && IsCatalogRoute(route))
            {
                Ensure(authenticated);
                return (ManagedReply(method, route, payload), Success);
            }
            if (WithChat && route.StartsWith(SessionsPath, StringComparison.Ordinal))
            {
                Ensure(authenticated);
                return (ChatReply(method, route, payload), Success);
            }
            if (PublicationResponse(method, route, authenticated, payload) is { } publication) return publication;
            if (HistoryFailure(method, route, authenticated) is { } failure) return failure;
            if (StopCase != null && route == "/api/v1/code/sessions/demo/stop")
            {
                Ensure(authenticated && method == "POST");
                return StopResponse(payload);
            }
            if (RejectFirstBrowser && route == "/api/v1/code/sessions/demo/browser" &&
                payload.GetProperty("op").GetString() == "open")
            {
                Ensure(authenticated && method == "POST");
                RejectFirstBrowser = false;
                return (new { message = "Workspace launch unavailable." }, ServiceUnavailable);
            }
            if (FailStatusRead && route == "/api/v1/code/sessions/demo")
            {
                Ensure(authenticated && method == "GET");
                FailStatusRead = false;
                return (new { message = "Reconnect to read status." }, ServiceUnavailable);
            }
            return (Respond(route, payload), Success);
        }

        private (object Body, string Status)? HistoryFailure(string method, string route, bool authenticated)
        {
            if (FailPageOnce && route.StartsWith("/api/v1/code/sessions/demo/history?", StringComparison.Ordinal))
            {
                Ensure(authenticated && method == "GET");
                FailPageOnce = false;
                return (new { message = "History interrupted." }, ServiceUnavailable);
            }
            if (FailOlderMessagesOnce && route.StartsWith(VoiceHistoryRoute, StringComparison.Ordinal) &&
                route.Contains("&before=prior", StringComparison.Ordinal))
            {
                Ensure(authenticated && method == "GET");
                FailOlderMessagesOnce = false;
                return (new { message = "Call history interrupted." }, ServiceUnavailable);
            }
            if (route.StartsWith(VoiceHistoryRoute, StringComparison.Ordinal))
            {
                ArchiveRequests++;
                if (DisabledSpeech)
                    return (new { error = "Code speech is disabled on this server." }, "404 Not Found");
                if (LegacyArchive && ArchiveRequests == 1)
                    return (new { error = "Task unavailable." }, "404 Not Found");
            }
            return null;
        }

        // Apply lost acknowledgements after the simulated server has processed the operation.
        private async Task<(object Body, string Status)?> ApplyReceiptAsync(string method, string route, bool authenticated,
            JsonElement payload, (object Body, string Status) response, CancellationToken token)
        {
            if (route.EndsWith("/approval", StringComparison.Ordinal))
            {
                Ensure(authenticated && method == "POST");
                if (Conflict)
                {
                    Conflict = false;
                    return (new { message = "A newer request is pending." }, "409 Conflict");
                }
            }
            if (WithQuestions && route.EndsWith("/answer", StringComparison.Ordinal) && LoseAnswerReceipt)
            {
                LoseAnswerReceipt = false;
                return (new { message = "The answer was saved but the receipt was lost." }, ServiceUnavailable);
            }
            if (WithSteering && route.EndsWith("/steer", StringComparison.Ordinal))
            {
                if (HoldSteeringReceipt is { } held)
                {
                    HoldSteeringReceipt = null;
                    await held.Task.WaitAsync(token);
                    return null;
                }
                if (LoseSteeringReceipt)
                {
                    LoseSteeringReceipt = false;
                    return (new { message = "The guidance was saved but the receipt was lost." }, ServiceUnavailable);
                }
            }
            if (route.EndsWith("/shell", StringComparison.Ordinal) && RejectAfter != null &&
                payload.TryGetProperty("action", out var action) && action.GetString() == RejectAfter)
            {
                // The debugger advanced its sequence, then the acknowledgement failed.
                RejectAfter = null;
                return (new { message = "No response from the guest." }, ServiceUnavailable);
            }
            return response;
        }

        private static async Task WriteReplyAsync(NetworkStream stream, object reply, string status, CancellationToken token)
        {
            byte[] body = JsonSerializer.SerializeToUtf8Bytes(reply, JsonSerializerOptions.Web);
            await stream.WriteAsync(Encoding.ASCII.GetBytes(
                $"HTTP/1.1 {status}\r\nConnection: close\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\n\r\n"), token);
            await stream.WriteAsync(body, token);
        }

        private object Respond(string route, JsonElement payload)
        {
            var endpoint = route.Split('?')[0].Split('/')[^1];
            if (SessionLoad != null && route.StartsWith(SessionsPath, StringComparison.Ordinal))
                return LoadedSessionReply(endpoint);

            if (Scale && endpoint == "history")
                return HistoryResponse(route);

            if (WithVoice && (route.StartsWith("/api/v1/code/voice/", StringComparison.Ordinal) ||
                route.StartsWith("/api/v1/code/speech", StringComparison.Ordinal)))
                return SpeechReply(endpoint, payload);
            switch (endpoint)
            {
                case "browser" when WithBrowser: return BrowserResponse(payload);
                case "speech" when DisabledSpeech: return new { calls = Array.Empty<CodeSpeechModel>(),
                    tts = Array.Empty<CodeSpeechModel>(), historyEnabled = false };
                case "speech": return new CodeSpeechCatalog([], []);
                case "history" when LegacyArchive: return new CodeVoicePage(
                    [new("previous-call", "user", "Check the calendar", DateTimeOffset.UtcNow, CallId: "call")]);
                case "history": return new { messages = Array.Empty<CodeVoiceMessage>() };
                case "calendar" or "layout" when WithAgents: return AgentResponse(endpoint, route);
                case "exchange" when WithTools: return new { token = FixtureToken, expiresAt = DateTimeOffset.UtcNow.AddSeconds(4), renewable = true };
                case "exchange" when WithEffort: return new { token = FixtureToken, expiresAt = DateTimeOffset.UtcNow.AddHours(1), renewable = true };
                case "exchange": return new { token = FixtureToken, expiresAt = DateTimeOffset.UtcNow.AddMinutes(10) };
                case "renew" when WithTools || WithEffort:
                    Ensure(!payload.EnumerateObject().Any());
                    Renewals++;
                    return new { expiresAt = DateTimeOffset.UtcNow.AddHours(1), renewable = false };
                case EditId or CheckId when WithTools:
                    Ensure(route == "/api/v1/code/sessions/demo/activity/" + endpoint);
                    DetailReads++;
                    return endpoint == EditId ? new CodeRunDetail(false, Patch: CapturedPatch) :
                        new CodeRunDetail(true, Output: CapturedOutput);
                case "capabilities": return CapabilitiesReply();
                default: return TaskReply(endpoint, route, payload);
            }
        }

        private CodeCapabilities CapabilitiesReply()
        {
            return new CodeCapabilities(true, 1, true, true,
            [new("managed", "Calendar", "main", "Managed", Shell: true, Interactive: true)
            {
                AgentDebug = true,
                AutoApproveTools = WithEffort ? ["code_workspace", "workspace_debug_start"] : null
            }],
            Interactive: true, ReviewScopes: true, Projects: WithQuestions)
            {
                BrowserSessions = WithBrowser,
                RepositoryOptional = WithChat,
                CustomBranches = WithEffort,
                DelegationModes = WithAgents ? ["standard", "team"] : null,
                AgentEdits = WithAgents,
                MediaInputs = WithMedia ? new()
                {
                    [ReviewModel] = ["image", "audio", "video"],
                    ["Compact"] = ["image"]
                } : null,
                Model = WithChat switch
                {
                    true => "gpt-5.4",
                    _ when WithQuestions => "Calendar QA",
                    _ => ReviewModel
                },
                Models = WithQuestions switch
                {
                    true => ["Calendar QA"],
                    _ when WithTools || WithEffort || WithVoice => [ReviewModel, "Compact", "Basic"],
                    _ => null
                },
                TurnModels = WithTools || WithQuestions || WithEffort,
                DraftScope = WithEffort || WithQuestions ? new string('b', 64) : null,
                ReasoningEfforts = WithTools || WithQuestions || WithEffort ? new()
                {
                    ["Calendar QA"] = ["medium", "high", "xhigh"],
                    [ReviewModel] = ["low", "medium", "high", "xhigh"],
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
        }

        private object TaskReply(string endpoint, string route, JsonElement payload)
        {
            switch (endpoint)
            {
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
                case "tree": return new CodeTree([FixtureScript]);
                case "diff": return task.Review!;
                case "file": return FileReply(route, payload);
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

        private object FileReply(string route, JsonElement payload)
        {
            if (route.Contains("&merge=target"))
                return new CodeMergePreview(FixtureScript, "blob", "const gap = 4;", "const gap = 8;",
                    "const gap = 12;", "<<<<<<< Current\nconst gap = 8;\n=======\nconst gap = 12;\n>>>>>>> Incoming", 1, "source-tip");
            if (payload.TryGetProperty("mergeRevision", out var tip))
            {
                if (tip.GetString() == "source-tip" && payload.GetProperty("content").GetString() == "const gap = 10;") Saves++;
                return task with { Version = 4 };
            }
            var query = route.Split("?path=", 2);
            var path = query.Length == 2 ? Uri.UnescapeDataString(query[1]) : FixtureScript;
            return new CodeFile(path, Saves == 0 ? "const gap = 8;" : "const gap = 10;", "blob");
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
                await ReadScopeAsync(RangeScope);
            });
            Ensure(review.Scope == RangeScope && review.Revision == detail!.Review!.Revision);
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
        await GuardedAsync(() => ConnectAsync(fixture.Start(), FixtureToken));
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
        Ensure(AgentDebug.Visibility == Visibility.Visible && AgentDebug.IsChecked is false);
        AgentDebug.IsChecked = true;
        await GuardedAsync(async () =>
        {
            Scope.SelectedIndex = ReviewViewModel.Scopes.Length;
            await ReadScopeAsync(RangeScope);
        });
        Ensure(review.Scope == RangeScope && review.Revision == detail!.Review!.Revision);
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
            await ReadFileAsync(FixtureScript);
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
        Ensure(!dirty && fixture.Saves == 1 && AgentDebug.IsChecked is false);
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
