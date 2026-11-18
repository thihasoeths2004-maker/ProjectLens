using ProjectLens.Components.Features.ExternalReview.Models;
using ProjectLens.Shared.DTOs;

static class ExternalReviewPhaseOrderChecks
{
    public static void Run(Action<bool,string> check)
    {
        var phases = new[] {
            new ExternalReviewPhaseOption(1,"First",10,true,"FIRST",Color:"#123456",AutomaticColor:"#654321",RowVersion:[1]),
            new ExternalReviewPhaseOption(2,"Second",20,true,"SECOND",AutomaticColor:"#111111",RowVersion:[2]),
            new ExternalReviewPhaseOption(3,"Inactive",30,false,"INACTIVE",AutomaticColor:"#222222",RowVersion:[3])
        };
        var draft = new ExternalReviewPhaseOrderDraft(); draft.Load(phases.Reverse());
        check(draft.Items.Select(p=>p.Id).SequenceEqual([1,2,3]) && !draft.IsDirty,"Order draft starts in saved order, including inactive phases");
        draft.Move(3,0);
        check(draft.IsDirty && draft.Items.Select(p=>p.Id).SequenceEqual([3,1,2]),"Inactive phases can be reordered without changing their activity");
        var edited = phases[0] with { Name="Saved edit", RowVersion=[9] };
        draft.PhaseSaved(edited);
        check(draft.Items.Select(p=>p.Id).SequenceEqual([3,1,2]) && draft.IsDirty,"Saving phase details retains pending list order");
        check(draft.GetOrder().Single(p=>p.Id==1).RowVersion.SequenceEqual(new byte[]{9}) &&
            draft.GetOrder().Single(p=>p.Id==2).RowVersion.SequenceEqual(new byte[]{2}),"Own phase save refreshes only its concurrency version");
        edited.RowVersion![0]=99;
        var request=draft.GetOrder(); request.Single(p=>p.Id==1).RowVersion[0]=77;
        check(draft.GetOrder().Single(p=>p.Id==1).RowVersion[0]==9,"Order draft protects its concurrency snapshot from mutable DTO arrays");
        draft.PhaseSaved(new(4,"New",40,true,"NEW",RowVersion:[4]));
        check(draft.Items.Select(p=>p.Id).SequenceEqual([3,1,2,4]),"New phase appends without discarding a pending reorder");
        draft.Reset();
        check(!draft.IsDirty && draft.Items.Select(p=>p.Id).SequenceEqual([1,2,3,4]) && draft.Items[0].Name=="Saved edit",
            "Reset affects order only and retains saved details/new phases");
        check(!draft.Move(1,-1) && !draft.Move(4,4) && !draft.Move(999,0) && !draft.IsDirty,"Boundary and unknown-phase moves leave the draft unchanged");
        check(draft.Items.Single(p=>p.Id==1).Color==phases[0].Color && draft.Items.Single(p=>p.Id==3).AutomaticColor==phases[2].AutomaticColor,
            "Reorder, reset and detail saves retain stable custom and automatic colors");
    }
}
