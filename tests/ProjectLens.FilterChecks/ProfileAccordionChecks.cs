using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ProjectLens.Components.Features.Profile.Components;
using ProjectLens.Components.Features.Profile.Pages;

internal static class ProfileAccordionChecks
{
    public static async Task RunAsync(IServiceProvider services, Action<bool, string> check)
    {
        await using var renderer = new AccordionRenderer(services);
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            await renderer.RenderProfileAsync();
            await renderer.ClickAccordionAsync("staff-details");
            check(renderer.OpenPanels().SequenceEqual(["staff-details"]), "Workspace accordion opens through its heading button");
            await renderer.ClickAccordionAsync("profile-projects");
            check(renderer.OpenPanels().SequenceEqual(["profile-projects"]), "Opening another Profile panel closes the previous panel");
            await renderer.ClickAccordionAsync("profile-security");
            await renderer.ClickSecurityAsync();
            var security = renderer.Security();
            check(renderer.HasPasswordForm(), "Expanded Account Security can open the password form");
            await renderer.ClickAccordionAsync("profile-work");
            check(renderer.OpenPanels().SequenceEqual(["profile-work"]) && renderer.HasPasswordForm() && ReferenceEquals(security, renderer.Security()),
                "Switching panels retains the Security component and password form instead of recreating fields");
            await renderer.ClickAccordionAsync("profile-security");
            check(renderer.HasPasswordForm() && renderer.OpenPanels().SequenceEqual(["profile-security"]) && !renderer.DisposedAnyComponent,
                "Returning to Security preserves the mounted form and other Profile component state");
            await renderer.ClickAccordionAsync("profile-security");
            check(!renderer.OpenPanels().Any(), "The open Profile panel can be collapsed so all panels are closed");
        });
    }

#pragma warning disable BL0006
    private sealed class AccordionRenderer(IServiceProvider services) : Renderer(services, services.GetRequiredService<ILoggerFactory>())
    {
        private int rootId;
        public bool DisposedAnyComponent { get; private set; }
        public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();
        protected override Task UpdateDisplayAsync(in RenderBatch batch)
        {
            DisposedAnyComponent |= batch.DisposedComponentIDs.Count > 0;
            return Task.CompletedTask;
        }
        protected override void HandleException(Exception exception) => throw new InvalidOperationException("Profile accordion rendering failed", exception);
        public async Task RenderProfileAsync()
        {
            rootId = AssignRootComponentId(InstantiateComponent(typeof(MyProfile)));
            await RenderRootComponentAsync(rootId, ParameterView.Empty);
        }
        private IEnumerable<(int Id, IComponent Component)> Descendants(int id)
        {
            var frames = GetCurrentRenderTreeFrames(id);
            for (var i = 0; i < frames.Count; i++)
            {
                var frame = frames.Array[i];
                if (frame.FrameType != RenderTreeFrameType.Component) continue;
                yield return (frame.ComponentId, frame.Component);
                foreach (var child in Descendants(frame.ComponentId)) yield return child;
            }
        }
        public IEnumerable<string> OpenPanels() => Descendants(rootId).Select(item => item.Component).OfType<ProfileAccordion>()
            .Where(panel => panel.Expanded).Select(panel => panel.Id).ToArray();
        public ProfileSecurity Security() => Descendants(rootId).Select(item => item.Component).OfType<ProfileSecurity>().Single();
        public bool HasPasswordForm()
        {
            var security = Descendants(rootId).Single(item => item.Component is ProfileAccordion panel && panel.Id == "profile-security");
            var frames = GetCurrentRenderTreeFrames(security.Id);
            return frames.Array.Take(frames.Count).Any(frame => frame.FrameType == RenderTreeFrameType.Attribute &&
                frame.AttributeName == "id" && Equals(frame.AttributeValue, "profile-password-form"));
        }
        public Task ClickAccordionAsync(string id)
        {
            var panel = Descendants(rootId).Single(item => item.Component is ProfileAccordion accordion && accordion.Id == id);
            return ClickFirstHandlerAsync(panel.Id);
        }
        public Task ClickSecurityAsync()
        {
            var panel = Descendants(rootId).Single(item => item.Component is ProfileAccordion accordion && accordion.Id == "profile-security");
            var frames = GetCurrentRenderTreeFrames(panel.Id);
            for (var i = 0; i < frames.Count; i++)
            {
                var frame = frames.Array[i];
                if (frame.FrameType != RenderTreeFrameType.Element || frame.ElementName != "button") continue;
                var content = frames.Array.Skip(i + 1).Take(frame.ElementSubtreeLength - 1).ToArray();
                if (!content.Any(item => item.FrameType == RenderTreeFrameType.Text && item.TextContent == "Change password")) continue;
                var handler = content.Single(item => item.FrameType == RenderTreeFrameType.Attribute && item.AttributeName == "onclick");
                return DispatchEventAsync(handler.AttributeEventHandlerId, null, new MouseEventArgs());
            }
            throw new InvalidOperationException("Change password button was not rendered");
        }
        private Task ClickFirstHandlerAsync(int componentId)
        {
            var frames = GetCurrentRenderTreeFrames(componentId);
            var handler = frames.Array.Take(frames.Count).First(frame => frame.FrameType == RenderTreeFrameType.Attribute &&
                frame.AttributeName == "onclick" && frame.AttributeEventHandlerId != 0);
            return DispatchEventAsync(handler.AttributeEventHandlerId, null, new MouseEventArgs());
        }
    }
#pragma warning restore BL0006
}
