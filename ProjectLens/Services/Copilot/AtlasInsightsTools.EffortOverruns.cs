using System.Text.Json.Nodes;

namespace ProjectLens.Infrastructure.Services.Copilot;

public sealed partial class AtlasInsightsTools
{
    // Compatibility adapter; the model uses the composable analyze_work tool.
    internal async Task<string> GetMyEffortOverrunsAsync(int projectId,int skip,int take)
    {
        if(projectId<0)throw new ArgumentException("Choose one project or all accessible projects.");
        var result=JsonNode.Parse(await WorkQueries.AnalyzeAsync(new AtlasWorkAnalysis{
            Scope="me",ProjectIds=projectId==0?[]:[projectId],GroupBy="task",Metric="overrunHours",Descending=true,
            Filter=new(){Skip=skip,Take=take,EffortOverrunOnly=true}}))!.AsObject();
        result["Tasks"]=result["Rows"]!.DeepClone();
        return result.ToJsonString();
    }
}