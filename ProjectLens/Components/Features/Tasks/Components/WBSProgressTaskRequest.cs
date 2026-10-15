using Microsoft.AspNetCore.Components;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Components.Features.Tasks.Components;

public sealed record WBSProgressTaskRequest(WBSProgressTaskSelection Selection, ElementReference Trigger);
