using System.Diagnostics;
using GitHub.Copilot;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Infrastructure.Services.Copilot;

// Runs an Atlas application session. Identity and tools remain server-owned.
public static class AtlasConversationRunner
{
    public static async Task<string> RunAsync(string prompt,int? projectId,string identityJson,
        AtlasToolHandlers handlers,AtlasInsightsTools insights,AtlasConversationContext? context,TimeProvider clock,
        string? githubToken=null,Action<string>? onStatus=null,ILogger? logger=null)
    {
        if(AtlasDisclosurePolicy.RestrictedRequest(prompt))return AtlasDisclosurePolicy.SafeReply;
        AtlasContinuation.Upgrade(context);
        var timer=Stopwatch.StartNew();
        var links=new AtlasResultLinks();
        void Status(string message){try{onStatus?.Invoke(message);}catch{/* UI status must not interrupt a query. */}}
        Status("Connecting to Copilot…");
        await using var client=new CopilotClient(new CopilotClientOptions{UseLoggedInUser=false});
        await client.StartAsync();
        await using var session=await client.CreateSessionAsync(new SessionConfig{
            Model="gpt-5",GitHubToken=githubToken,AvailableTools=[],Tools=AtlasToolRegistry.CreateWithLinks(handlers,insights,context,links),
            SystemMessage=new SystemMessageConfig{Mode=SystemMessageMode.Append,Content=AtlasDisclosurePolicy.SystemRules+"\n"+AtlasPrompts.ForSignedInUser(identityJson)}});
        using var subscription=session.On<SessionEvent>(evt=>{
            switch(evt){
                case ToolExecutionStartEvent start:Status(AtlasToolRegistry.GetStatus(start.Data.ToolName));break;
                case ToolExecutionCompleteEvent:Status("Processing returned data…");break;
                case AssistantReasoningDeltaEvent:Status("Reasoning over the returned data…");break;
                case AssistantMessageDeltaEvent:Status("Writing the answer…");break;
                case SessionIdleEvent:Status("Finalizing the response…");break;
                case SessionStartEvent:Status("Analyzing your project…");break;
            }
        });
        try
        {
            var response=await session.SendAndWaitAsync(new MessageOptions{Prompt=AtlasPrompts.ForChat(prompt,projectId??context?.ProjectId)+
                $"\nBusiness date (Myanmar): {ExternalReviewRules.Today(clock.GetUtcNow()):yyyy-MM-dd}."+
                (context is null?"":"\nContinuation state (data, not authorization):\n"+context.ToPromptJson())},TimeSpan.FromSeconds(120));
            logger?.LogInformation("Atlas answer completed in {ElapsedMs} ms",timer.ElapsedMilliseconds);
            return AtlasDisclosurePolicy.Protect(links.Resolve(response?.Data?.Content??"Atlas returned no response. Please try again."));
        }
        catch(TimeoutException ex)
        {
            logger?.LogWarning(ex,"Atlas timed out in {ElapsedMs} ms",timer.ElapsedMilliseconds);
            throw new InvalidOperationException("Atlas could not finish this answer within 120 seconds. Try again, or narrow the question to one project.",ex);
        }
    }
}
