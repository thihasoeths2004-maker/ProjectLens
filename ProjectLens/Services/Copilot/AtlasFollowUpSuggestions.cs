using System.Text.RegularExpressions;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Infrastructure.Services.Copilot;

public sealed record AtlasFollowUp(string Label, string Prompt);

public static class AtlasFollowUpSuggestions
{
    // Suggestions describe this answer, never an earlier conversation page.
    public static List<AtlasFollowUp> Build(AtlasConversationContext context, string question,
        bool isTaskList, int displayedTasks, string presentation)
    {
        var suggestions = new List<AtlasFollowUp>();
        if (!context.HasToolResultsThisTurn || context.HadToolErrorThisTurn || context.TurnResults.Count == 0)
            return suggestions;
        var latest = context.TurnResults.LastOrDefault(result => result.Tool == (isTaskList?"query_tasks":"analyze_work"))
            ?? context.TurnResults.LastOrDefault(result => result.Tool == "get_my_effort_overruns") ?? context.TurnResults[^1];
        bool Mentions(string pattern) => Regex.IsMatch(question, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (Mentions(@"\b((just|only)\s+(the\s+)?(number|count)|no\s+(follow[- ]?ups|suggestions))\b"))
            return suggestions;
        var projectIds = context.TurnResults.Where(r => r.ProjectId > 0).Select(r => r.ProjectId).Distinct().ToArray();
        var scope = projectIds.Length == 1 && projectIds[0] == context.ProjectId && !string.IsNullOrWhiteSpace(context.ProjectName)
            ? $"the \"{context.ProjectName}\" project" : null;
        var taskQuestion = isTaskList || Mentions(@"\b(tasks?|cards|table|next|rows)\b");
        var taskPage = latest.Tool is "get_project_tasks" or "get_staff_tasks" or "get_task_exceptions" or "get_my_effort_overruns" or "query_tasks" or "analyze_work";
        var countOnly = !isTaskList && Mentions(@"\b(how many|count|total number)\b");
        if (countOnly && taskPage && latest.TotalCount > 0 && scope is not null)
        {
            suggestions.Add(new("View matching tasks", $"Show the first 10 tasks matching the count you just gave for {scope}, keeping the same filters."));
            if (!Mentions(@"\b(completed|finished|not started|in progress|on hold|cancelled|canceled)\b"))
                suggestions.Add(new("Status breakdown", $"Break down the tasks matching that count by status in {scope}, keeping the same filters and counting each task once."));
            return suggestions;
        }
        var matchingPage = latest.Tool switch
        {
            "get_project_history" => Mentions(@"\b(history|changes|events|next)\b"),
            "get_external_reviews" => Mentions(@"\b(reviews?|findings|next)\b"),
            "get_project_members" or "get_team_workload" => Mentions(@"\b(members?|workload|people|next)\b"),
            "analyze_work" => true,
            _ => taskPage && taskQuestion
        };

        // A total is not enough: an empty/out-of-range page has nothing to continue from.
        if (latest.ReturnedCount > 0 && latest.NextOffset > latest.Offset &&
            latest.NextOffset < latest.TotalCount && matchingPage && !countOnly && (!isTaskList || displayedTasks > 0) &&
            context.TurnResults.Count(r => r.TotalCount.HasValue && r.ReturnedCount.HasValue) == 1)
        {
            var subject = latest.Tool switch
            {
                "get_project_history" => "history events", "get_external_reviews" => "review findings",
                "get_project_members" or "get_team_workload" => "members",
                "analyze_work" => latest.RowKind switch {"project"=>"projects","member"=>"members","phase"=>"phases","status"=>"status groups",_=>"tasks"}, _ => "tasks"
            };
            suggestions.Add(new($"Next 10 {subject}", $"Show the next 10 {subject}{(scope is null ? "" : $" in {scope}")} using the same filters and ordering."));
        }
        if (taskPage && taskQuestion && (latest.ReturnedCount == 0 || isTaskList && displayedTasks == 0))
        {
            // Offer a useful way out of a narrow empty search, not fictitious paging or display actions.
            if (scope is not null && Mentions(@"\b(overdue|due|completed|finished|assigned|reviewer|status|phase|named|called|containing)\b"))
                suggestions.Add(new("All project tasks", $"List all tasks in {scope} without the previous task filters."));
            return suggestions;
        }
        if (isTaskList && displayedTasks > 0 && context.TaskResults.Count == 1)
        {
            if (!presentation.Equals("cards", StringComparison.OrdinalIgnoreCase))
                suggestions.Add(new("Show as cards", "Show these same task results as cards, keeping the filters and page."));
            if (!presentation.Equals("table", StringComparison.OrdinalIgnoreCase))
                suggestions.Add(new("Show as table", "Show these same task results as a table, keeping the filters and page."));
        }
        else if (scope is not null && context.TurnResults.Any(r => r.Tool == "get_project_progress") &&
                 !context.TurnResults.Any(r => r.TotalCount == 0))
        {
            if (Mentions(@"\b(risk|late|delay|deadline|health|focus|priority|priorities)\b") &&
                !context.TurnResults.Any(r => r.Tool == "get_task_exceptions"))
                suggestions.Add(new("Check overdue tasks", $"Which unfinished tasks are overdue in {scope}?"));
            if (Mentions(@"\b(progress|complete|completion|health|summary|summarize|overview)\b") && !Mentions(@"\bphase\b"))
                suggestions.Add(new("Compare phase progress", $"Compare completion across the phases of {scope} and identify the phase furthest behind."));
        }
        return suggestions.DistinctBy(s => s.Prompt).Take(3).ToList();
    }
}
