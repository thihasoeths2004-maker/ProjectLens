using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using Microsoft.Extensions.Options;
using System.Text.RegularExpressions;
using ProjectLens.Components.Features.Profile.Pages;
using ProjectLens.Services;

internal static class ProfilePhotoChecks
{
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");

    public static async Task RunAsync(Action<bool, string> check)
    {
        var repository = new PhotoRepository();
        var storage = new PhotoStorage();
        StaffProfilePhotoService Service(string? identity = "Test", string? id = "42") => new(
            new PhotoAuthentication(identity, id), repository, storage, NullLogger<StaffProfilePhotoService>.Instance);
        var file = new PhotoFile(Png);
        foreach (var (identity, id) in new (string?, string?)[] { (null, "42"), ("Test", null), ("Test", "other"), ("Test", "0"), ("Test", "-1") })
        {
            await ExpectFailure<UnauthorizedAccessException>(() => Service(identity, id).UpdateCurrentAsync(file, false));
            check(repository.ReadIds.Count == 0 && storage.Saves == 0, "Invalid photo-update identity cannot access data or write files");
        }
        await ExpectFailure<ArgumentException>(() => Service().UpdateCurrentAsync(null, false));
        await ExpectFailure<ArgumentException>(() => Service().UpdateCurrentAsync(file, true));
        check(repository.ReadIds.Count == 0, "Ambiguous or empty photo operations are rejected before data access");

        var url = await Service().UpdateCurrentAsync(file, false);
        check(url == "/uploads/staff/new.png" && repository.Photos[42] == url && repository.Photos[7] == "/uploads/staff/other.png" &&
              repository.ReadIds.SequenceEqual([42]) && repository.WriteIds.SequenceEqual([42]) && storage.LastStaffId == "PL-0042",
            "Photo replacement targets only the authenticated staff ID and leaves other staff unchanged");
        check(storage.Deleted.SequenceEqual(["/uploads/staff/old.png"]), "Old file is cleaned up only after its reference is replaced");
        repository.Photos[42] = "/uploads/staff/old.png";
        repository.FailUpdate = true;
        storage.Deleted.Clear();
        await ExpectFailure<IOException>(() => Service().UpdateCurrentAsync(file, false));
        check(repository.Photos[42] == "/uploads/staff/old.png" && storage.Deleted.SequenceEqual(["/uploads/staff/new.png"]),
            "Failed database updates preserve the previous photo and clean up the unused upload");
        repository.FailUpdate = false;
        repository.Conflict = true;
        storage.Deleted.Clear();
        await ExpectFailure<InvalidOperationException>(() => Service().UpdateCurrentAsync(file, false));
        check(repository.Photos[42] == "/uploads/staff/old.png" && storage.Deleted.SequenceEqual(["/uploads/staff/new.png"]),
            "Concurrent photo edits are rejected without overwriting the saved reference");
        repository.Conflict = false;
        repository.FailAfterCommit = true;
        storage.Deleted.Clear();
        await ExpectFailure<IOException>(() => Service().UpdateCurrentAsync(file, false));
        check(repository.Photos[42] == "/uploads/staff/new.png" && storage.Deleted.Count == 0,
            "Ambiguous failures after a commit never delete a referenced photo");
        repository.FailAfterCommit = false;
        repository.Photos[42] = "/uploads/staff/shared.png";
        repository.Photos[7] = "/uploads/staff/shared.png";
        storage.Deleted.Clear();
        check(await Service().UpdateCurrentAsync(null, true) is null && repository.Photos[42] is null &&
              repository.Photos[7] == "/uploads/staff/shared.png" && storage.Deleted.Count == 0,
            "Removing a photo clears only the owner and retains files used by another staff member");
        repository.Photos[42] = "/uploads/staff/old.png";
        storage.FailDelete = true;
        check(await Service().UpdateCurrentAsync(file, false) == "/uploads/staff/new.png", "Cleanup failure does not turn a committed save into a failed update");
        storage.FailDelete = false;
        storage.FailSave = true;
        var writes = repository.WriteIds.Count;
        await ExpectFailure<IOException>(() => Service().UpdateCurrentAsync(file, false));
        check(repository.WriteIds.Count == writes && repository.Photos[42] == "/uploads/staff/new.png",
            "Storage failure cannot change the staff photo reference");
        storage.FailSave = false;
        repository.Photos.Remove(42);
        var saves = storage.Saves;
        await ExpectFailure<InvalidOperationException>(() => Service().UpdateCurrentAsync(file, false));
        check(storage.Saves == saves, "Missing staff records cannot upload orphaned photos");

        await ExpectFailure<InvalidDataException>(() => StaffPhotoStorage.ReadValidatedAsync(new PhotoFile(Png, "image/svg+xml")));
        await ExpectFailure<InvalidDataException>(() => StaffPhotoStorage.ReadValidatedAsync(new PhotoFile(Png, declaredSize: 0)));
        await ExpectFailure<InvalidDataException>(() => StaffPhotoStorage.ReadValidatedAsync(new PhotoFile(Png, declaredSize: StaffPhotoStorage.MaxPhotoSize + 1)));
        await ExpectFailure<InvalidDataException>(() => StaffPhotoStorage.ReadValidatedAsync(new PhotoFile("<html>not an image</html>"u8.ToArray())));
        await ExpectFailure<InvalidDataException>(() => StaffPhotoStorage.ReadValidatedAsync(new PhotoFile(new byte[StaffPhotoStorage.MaxPhotoSize + 1], declaredSize: 1)));
        check((await StaffPhotoStorage.ReadValidatedAsync(file)).SequenceEqual(Png), "Upload validation rejects unsupported, empty, oversized and disguised files and accepts PNG bytes");

        var root = Path.GetFullPath("artifacts/profile-photo-storage-checks");
        var disk = new StaffPhotoStorage(new PhotoEnvironment(root), Options.Create(new StaffPhotoStorageOptions()));
        var first = await disk.SaveAsync(file, "PL-0042");
        var second = await disk.SaveAsync(file, "PL-0042");
        string Physical(string path) => Path.Combine(root, path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
        check(first != second && (await File.ReadAllBytesAsync(Physical(first))).SequenceEqual(Png) && File.Exists(Physical(second)),
            "Same-name uploads receive independent paths and persist validated bytes");
        disk.Delete(first);
        check(!File.Exists(Physical(first)) && File.Exists(Physical(second)), "Deleting an uploaded photo leaves other uploads intact");
        disk.Delete(second);

        check(Regex.IsMatch(Path.GetFileName(first), "^PL-0042_profile_[0-9]{8}T[0-9]{9}Z_[a-f0-9]{32}\\.png$"),
            "Default filename includes the database staff ID, UTC timestamp and unique suffix");
        check(!StaffPhotoStorageOptions.IsValidFormat("../{staffId}_{uniqueId}") &&
              !StaffPhotoStorageOptions.IsValidFormat("{staffId}_{timestamp}") &&
              !StaffPhotoStorageOptions.IsValidFormat("{uniqueId}") &&
              !StaffPhotoStorageOptions.IsValidFormat("{staffId}_{unknown}_{uniqueId}"),
            "Filename configuration rejects paths, unknown tokens and missing identity or uniqueness");
        var customDisk = new StaffPhotoStorage(new PhotoEnvironment(root), Options.Create(
            new StaffPhotoStorageOptions { FileNameFormat = "avatar_{staffId}_{uniqueId}" }));
        var custom = await customDisk.SaveAsync(file, "PL/0042");
        check(Regex.IsMatch(Path.GetFileName(custom), "^avatar_PL_0042_[a-f0-9]{32}\\.png$"),
            "Custom naming format is applied and unsafe staff ID characters cannot become a path");
        customDisk.Delete(custom);

        await CheckPageAsync(check, file);
    }

    private static async Task CheckPageAsync(Action<bool, string> check, IBrowserFile file)
    {
        var service = new PagePhotoService();
        await using var services = new ServiceCollection().AddLogging().AddSingleton<Radzen.NotificationService>().AddSingleton<IStaffProfileService>(new PageProfileService())
            .AddSingleton<IStaffProfilePhotoService>(service)
            .AddSingleton<IStaffProfileProjectsService, ProfileProjectChecks.PageProjectsService>()
            .AddSingleton<IStaffProfileWorkSummaryService, ProfileWorkChecks.PageWorkService>()
            .AddSingleton<IJSRuntime, HolidayTestJS>().BuildServiceProvider();
        await using var renderer = new PhotoRenderer(services);
        var page = await renderer.Dispatcher.InvokeAsync(renderer.RenderPageAsync);
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        T Field<T>(string name) => (T)typeof(MyProfile).GetField(name, flags)!.GetValue(page)!;
        async Task Call(string name, params object?[] args) => await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var result = typeof(MyProfile).GetMethod(name, flags)!.Invoke(page, args);
            if (result is Task task) await task;
            typeof(ComponentBase).GetMethod("StateHasChanged", flags)!.Invoke(page, null);
        });
        var original = Field<StaffProfile>("profile");
        await Call("OpenPhotoViewer", original.PhotoUrl);
        check(Field<string>("viewerPhotoUrl") == original.PhotoUrl && service.Calls == 0,
            "Photo enlargement displays the saved image without writing profile data");
        await Call("ClosePhotoViewerAsync");
        await Call("BeginPhotoEdit");
        await Call("OnPhotoSelected", new InputFileChangeEventArgs([file]));
        check(Field<string>("draftPhotoUrl").StartsWith("data:image/png;base64,") && Field<StaffProfile>("profile") == original && service.Calls == 0,
            "Selecting a photo creates a preview without changing saved data");
        await Call("CancelPhotoEdit");
        check(!Field<bool>("isEditingPhoto") && Field<StaffProfile>("profile") == original && service.Calls == 0,
            "Cancelling an upload discards the draft without any photo update");
        await Call("BeginPhotoEdit");
        await Call("RemoveDraftPhoto");
        await Call("CancelPhotoEdit");
        check(Field<StaffProfile>("profile").PhotoUrl == original.PhotoUrl && service.Calls == 0,
            "Cancelling photo removal retains the saved photo");
        await Call("BeginPhotoEdit");
        await Call("OnPhotoSelected", new InputFileChangeEventArgs([file]));
        await Call("OnPhotoSelected", new InputFileChangeEventArgs([new PhotoFile(Png, "image/svg+xml")]));
        check(Field<BufferedProfilePhoto>("pendingPhoto").ContentType == "image/png" && Field<string>("photoError").Contains("JPG"),
            "An invalid later selection retains the previously validated buffered draft");
        service.Fail = true;
        await Call("SavePhotoAsync");
        check(Field<bool>("isEditingPhoto") && Field<StaffProfile>("profile").PhotoUrl == original.PhotoUrl &&
              Field<string>("photoError").Contains("Could not save"), "Save failure keeps the editor, draft and prior saved photo for retry");
        service.Fail = false;
        await Call("SavePhotoAsync");
        check(!Field<bool>("isEditingPhoto") && Field<StaffProfile>("profile").PhotoUrl == "/uploads/staff/saved.png" &&
              Field<string>("photoStatus") == "Profile photo updated.", "Successful save refreshes the header photo and closes the editor");
        await Call("BeginPhotoEdit");
        await Call("RemoveDraftPhoto");
        await Call("SavePhotoAsync");
        check(Field<StaffProfile>("profile").PhotoUrl is null && service.LastRemove && Field<string>("photoStatus") == "Profile photo removed.",
            "Saving removal clears the photo and restores the initials fallback");
        await Call("BeginPhotoEdit");
        await Call("OnPhotoSelected", new InputFileChangeEventArgs([file]));
        await Call("OnPreviewError");
        var calls = service.Calls;
        await Call("SavePhotoAsync");
        check(service.Calls == calls && Field<string>("photoError").Contains("cannot be displayed"), "An undecodable selected preview cannot be saved");
    }

    private static async Task ExpectFailure<T>(Func<Task> action) where T : Exception
    {
        try { await action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}");
    }

    public sealed class PagePhotoService : IStaffProfilePhotoService
    {
        public int Calls;
        public bool Fail, LastRemove;
        public Task<string?> UpdateCurrentAsync(IBrowserFile? photo, bool removePhoto, CancellationToken cancellationToken = default)
        {
            Calls++; LastRemove = removePhoto;
            return Fail ? Task.FromException<string?>(new IOException("Save failed")) : Task.FromResult(removePhoto ? null : "/uploads/staff/saved.png");
        }
    }
    private sealed class PageProfileService : IStaffProfileService
    {
        public Task<StaffProfile?> GetCurrentAsync(CancellationToken cancellationToken = default) => Task.FromResult<StaffProfile?>(
            new("Min Thant", "PL-0042", new(2024, 1, 15), "/uploads/staff/old.png", "Engineering", "Platform", "Project Manager"));
    }
    private sealed class PhotoAuthentication(string? identity, string? id) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(new AuthenticationState(new ClaimsPrincipal(
            new ClaimsIdentity(id is null ? [] : [new Claim(ClaimTypes.NameIdentifier, id)], identity))));
    }
    private sealed class PhotoRepository : IStaffProfilePhotoRepository
    {
        public readonly Dictionary<int, string?> Photos = new() { [42] = "/uploads/staff/old.png", [7] = "/uploads/staff/other.png" };
        public readonly List<int> ReadIds = [], WriteIds = [];
        public bool FailUpdate, Conflict, FailAfterCommit;
        public Task<ProfilePhotoSnapshot?> GetAsync(int id, CancellationToken token)
        { ReadIds.Add(id); return Task.FromResult(Photos.TryGetValue(id, out var url) ? new ProfilePhotoSnapshot("PL-0042", url) : null); }
        public Task<bool> TryUpdateAsync(int id, string? previous, string? next, CancellationToken token)
        {
            WriteIds.Add(id);
            if (FailUpdate) throw new IOException("Before commit");
            if (Conflict || !Photos.TryGetValue(id, out var url) || url != previous) return Task.FromResult(false);
            Photos[id] = next;
            if (FailAfterCommit) throw new IOException("After commit");
            return Task.FromResult(true);
        }
        public Task<bool> IsReferencedAsync(string url) => Task.FromResult(Photos.Values.Contains(url));
    }
    private sealed class PhotoStorage : IStaffPhotoStorage
    {
        public readonly List<string?> Deleted = [];
        public int Saves;
        public bool FailDelete, FailSave;
        public string? LastStaffId;
        public Task<string> SaveAsync(IBrowserFile photo, string staffId, CancellationToken token = default)
        { Saves++; LastStaffId = staffId; return FailSave ? Task.FromException<string>(new IOException()) : Task.FromResult("/uploads/staff/new.png"); }
        public void Delete(string? url) { if (FailDelete) throw new IOException(); Deleted.Add(url); }
    }
    private sealed class PhotoFile(byte[] bytes, string type = "image/png", long? declaredSize = null) : IBrowserFile
    {
        public string Name => "test.png";
        public DateTimeOffset LastModified => DateTimeOffset.UnixEpoch;
        public long Size => declaredSize ?? bytes.LongLength;
        public string ContentType => type;
        public Stream OpenReadStream(long maxAllowedSize = 512000, CancellationToken cancellationToken = default) => new MemoryStream(bytes);
    }
    private sealed class PhotoEnvironment(string root) : IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = root;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ApplicationName { get; set; } = "PhotoChecks";
        public string EnvironmentName { get; set; } = "Test";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
#pragma warning disable BL0006
    private sealed class PhotoRenderer(IServiceProvider services) : Renderer(services, services.GetRequiredService<ILoggerFactory>())
    {
        public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();
        protected override Task UpdateDisplayAsync(in RenderBatch batch) => Task.CompletedTask;
        protected override void HandleException(Exception exception) => throw new InvalidOperationException("Profile rendering failed", exception);
        public async Task<MyProfile> RenderPageAsync()
        {
            var page = (MyProfile)InstantiateComponent(typeof(MyProfile));
            await RenderRootComponentAsync(AssignRootComponentId(page), ParameterView.Empty);
            return page;
        }
    }
#pragma warning restore BL0006
}
