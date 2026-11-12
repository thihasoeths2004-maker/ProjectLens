using System.Text.Json;
using Microsoft.JSInterop;

namespace ProjectLens.Components.Pages;

public partial class Atlas
{
    private bool isExpanded;
    private bool sessionLoaded;
    private string? sessionStorageKey;
    private string? sessionNotice;
    private readonly SemaphoreSlim sessionSaveGate = new(1, 1);
    private const long MaxSessionBytes = 5 * 1024 * 1024;

    private sealed class SessionSnapshot
    {
        public SessionSnapshot() { }
        public int Version { get; set; } = 1;
        public Guid ActiveId { get; set; }
        public List<Conversation> Conversations { get; set; } = [];
    }

    private async Task ToggleExpandedAsync()
    {
        isExpanded = !isExpanded;
        if (module is not null)
        {
            try { await module.InvokeVoidAsync("setExpanded", rootRef, isExpanded); }
            catch (JSException) { }
        }
    }

    private async Task RestoreSessionAsync()
    {
        try
        {
            if (module is null || sessionStorageKey is null) return;
            await using var reference = await module.InvokeAsync<IJSStreamReference?>("loadSession", sessionStorageKey);
            if (reference is null) return;
            await using var stream = await reference.OpenReadStreamAsync(MaxSessionBytes);
            var snapshot = await JsonSerializer.DeserializeAsync<SessionSnapshot>(stream);
            if (snapshot is not { Version: 1, Conversations.Count: > 0 } ||
                snapshot.Conversations.Any(c => c is null || c.Messages is null || c.Title is null ||
                    c.Messages.Any(m => m is null || m.Text is null || m.Question is null || m.FollowUps is null || m.TaskColumns is null ||
                        m.FollowUps.Any(f => f is null || f.Label is null || f.Prompt is null) ||
                        m.TaskColumns.Any(column => column is null || column.Key is null || column.Label is null) ||
                        m.TaskCards is not null && m.TaskCards.Any(t => t is null || t.Phases is null ||
                            t.Phases.Any(p => p is null || p.CustomFields is null || p.CustomFields.Any(f => f is null))))))
                return;
            foreach (var message in snapshot.Conversations.SelectMany(c => c.Messages).Where(m => m.IsPending))
            {
                message.IsPending = false;
                message.IsError = true;
                message.Text = "This response was interrupted when you left Atlas. Choose Try again to continue.";
                message.FollowUps.Clear();
            }
            conversations.Clear();
            conversations.AddRange(snapshot.Conversations);
            activeConversation = conversations.FirstOrDefault(c => c.Id == snapshot.ActiveId) ?? conversations[0];
            forceScroll = true;
        }
        catch (Exception ex) when (ex is JsonException or JSException or IOException or NotSupportedException)
        {
            Logger.LogDebug(ex, "Atlas browser-session history could not be restored");
            sessionNotice = "Previous browser history could not be restored. You can start a new conversation.";
        }
        finally { sessionLoaded = true; }
    }

    private async Task SaveSessionAsync()
    {
        if (!sessionLoaded || disposed || module is null || sessionStorageKey is null) return;
        await sessionSaveGate.WaitAsync();
        try
        {
            if (disposed || module is null) return;
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new SessionSnapshot
            {
                ActiveId = activeConversation.Id,
                Conversations = conversations.ToList()
            });
            bool saved = false;
            if (bytes.Length <= MaxSessionBytes)
            {
                using var stream = new MemoryStream(bytes);
                using var reference = new DotNetStreamReference(stream);
                saved = await module.InvokeAsync<bool>("saveSession", sessionStorageKey, reference);
            }
            sessionNotice = saved ? null : "Browser history could not be saved. Keep this page open to retain your latest messages.";
        }
        catch (Exception ex) when (ex is JSException or IOException or NotSupportedException)
        {
            Logger.LogDebug(ex, "Atlas browser-session history could not be saved");
            sessionNotice = "Browser history could not be saved. Keep this page open to retain your latest messages.";
        }
        finally { sessionSaveGate.Release(); }
    }
}
