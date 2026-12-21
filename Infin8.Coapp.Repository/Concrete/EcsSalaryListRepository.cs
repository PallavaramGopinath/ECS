using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Microsoft.EntityFrameworkCore;

namespace Infin8.Coapp.Repository;

public sealed partial class EcsFinalDemandRepository
{
    // History must survive deletion, office moves, renamed members and a change of financial year.
    // Read only the index fields. The member payload and archived files stay on the server.
    public Task<List<SalaryListVM>> SalaryListsAsync(string branch) =>
        db.Database.SqlQuery<SalaryListVM>($"""
            select s.demand_id as "DemandId", s.office_id as "OfficeId", s.version as "Version",
                   s.display_data->>'office' as "OfficeName",
                   (s.display_data->>'calculation_date')::date as "CalculationDate",
                   (s.display_data->>'due_date')::date as "DueDate",
                   jsonb_array_length(s.display_data->'members') as "Members",
                   s.generated_at as "GeneratedAt", s.usr_id as "GeneratedBy",
                   s.total as "Total", s.excluded as "Excluded",
                   not exists (select 1 from mem_demand_master m join mem_demand_status o using(brcode,demand_id)
                     where m.brcode=s.brcode and m.demand_id=s.demand_id and o.office_id=s.office_id
                     and not m.demandmaster_delete and m.voc_status='V' and m.ecs41_origin='preliminary'
                     and m.ecs41_version=s.version and o.ecs41_version=s.version and o.is_active
                     and not m.isdemandupdated) as "Historical",
                   d.dispatched_at as "DispatchedAt", d.usr_id as "DispatchedBy", d.evidence as "Evidence"
              from ecs41_office_snapshot s
              left join lateral (select dispatched_at, usr_id, evidence from ecs41_dispatch a
                  where a.brcode=s.brcode and a.demand_id=s.demand_id and a.office_id=s.office_id
                    and a.version=s.version order by dispatched_at desc limit 1) d on true
             where s.brcode={branch}
             order by s.generated_at desc, s.demand_id desc, "OfficeName", s.office_id
            """).ToListAsync();

    private IQueryable<Ecs41OfficeSnapshot> Snapshot(string branch,decimal id,decimal office,long version) =>
        db.Ecs41OfficeSnapshot.AsNoTracking().Where(s=>s.BrCode==branch && s.Demand_Id==id &&
            s.Office_Id==office && s.Version==version);

    public Task<byte[]?> SalaryCopyAsync(string branch,decimal id,decimal office,long version) =>
        Snapshot(branch,id,office,version).Where(s=>s.Template_Version=="salary-v1" && s.Output_Format=="html+xlsx")
            .Select(s=>s.Rendered_Copy).SingleOrDefaultAsync();

    public async Task<bool> CanDispatchAsync(string branch,decimal id,decimal office,long version) =>
        await Snapshot(branch,id,office,version).AnyAsync() &&
        !await db.Ecs41Dispatch.AnyAsync(d=>d.BrCode==branch && d.Demand_Id==id && d.Office_Id==office && d.Version==version);
}
