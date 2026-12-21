using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using Infin8.Coapp.Utility;

namespace Infin8.Coapp.BusinessLogic;

public static class EcsSalaryList
{
    private const string Title="Preliminary salary demand";
    private static readonly string[] Columns=["Employee no.","Member no.","Member name","Loan principal",
        "Loan interest","Loan penal","Deposits","RD","Sundry debtor","Projected¹","Deduct"];
    private sealed record Row(string Employee,string Number,string Name,decimal[] Amounts);
    private static readonly CultureInfo Culture=CultureInfo.GetCultureInfo("en-IN");

    public static Ecs41OfficeSnapshot Create(Mem_Demand_Master master,decimal office,string officeName,
        string society,DateTime generated,List<Mem_Demand> lines,IReadOnlyDictionary<decimal,EcsDemandMemberRow> members,
        IReadOnlyDictionary<decimal,decimal> estimates)
    {
        if (master.Ecs41_Origin!="preliminary" || master.Ecs41_Version is not long version || version<=0 ||
            master.IsDemandUpdated || master.IsRecoveryUpdated || master.IsRecoveryAppropriated ||
            master.DemandMaster_Delete || master.Voc_Status!="V" || master.Usr_Id<=0 ||
            string.IsNullOrWhiteSpace(master.BrCode) || string.IsNullOrWhiteSpace(officeName) ||
            master.DemandCalculationDate is not DateTime calc || master.DemandDate is not DateTime due ||
            lines.Count==0 || lines.Any(l=>l.BrCode!=master.BrCode || l.Demand_Id!=master.Demand_Id ||
                l.Ecs41_Version!=version || !l.Is_Active || l.Is_Appropriated || l.Is_Recovery_Saved ||
                !members.TryGetValue(l.Mem_Id,out var m) || m.OfficeId!=office))
            throw new InvalidOperationException($"Check preliminary calculation {master.Demand_Id}, office {office}.");
        var totals=EcsDemandHandler.Totals(lines);
        EcsDemandHandler.Sundry(lines);
        List<Row> rows=[];
        var excluded=new List<object>();
        var identities=new List<object>();
        foreach(var g in lines.GroupBy(l=>l.Mem_Id).OrderBy(g=>members[g.Key].MemberNo,StringComparer.Ordinal).ThenBy(g=>g.Key))
        {
            var m=members[g.Key];
            if (g.Any(l=>l.Stop_Demand)!=g.All(l=>l.Stop_Demand) || m.MemberStatus==2 && !g.First().Stop_Demand)
                throw new InvalidOperationException($"Check stop flags for member {m.MemId}.");
            decimal total=g.Sum(l=>(decimal)l.Total_Demand);
            if (g.First().Stop_Demand)
            {
                excluded.Add(new {m.MemId,m.MemberNo,m.PerNo,m.MemberName,total,reason=m.MemberStatus==2?"inactive":"stopped"});
                continue;
            }
            var loans=g.Where(l=>l.Demand_Type=="L").ToList();
            decimal Other(string type)=>g.Where(l=>l.Demand_Type==type).Sum(l=>(decimal)l.Total_Demand);
            var principal=loans.Sum(l=>(decimal)l.Loan_Prl_Arrear+(decimal)l.Loan_Prl_Current);
            var interest=loans.Sum(l=>(decimal)l.Loan_Int_Arrear+(decimal)l.Loan_Int_Current);
            var penal=loans.Sum(l=>(decimal)l.Loan_PI_Arrear+(decimal)l.Loan_PI_Current);
            var projected=loans.Sum(l=>estimates.GetValueOrDefault(l.Loan_Id));
            decimal[] amounts=[principal,interest,penal,Other("D"),Other("R"),Other("S"),projected,total];
            if (amounts.Take(6).Sum()!=total || projected<0 || projected>interest+penal ||
                string.IsNullOrWhiteSpace(m.MemberNo) || string.IsNullOrWhiteSpace(m.MemberName))
                throw new InvalidOperationException($"Check salary details for member {m.MemId}.");
            var row=new Row(m.PerNo??"",m.MemberNo,m.MemberName,amounts);
            rows.Add(row);
            identities.Add(new {m.MemId,row.Employee,row.Number,row.Name,row.Amounts});
        }
        var sums=Enumerable.Range(0,8).Select(i=>rows.Sum(r=>r.Amounts[i])).ToArray();
        if (sums[^1]!=totals.Salary) throw new InvalidOperationException($"Office {office} does not reconcile.");
        var snapshot=new Ecs41OfficeSnapshot { BrCode=master.BrCode,Demand_Id=master.Demand_Id,Office_Id=office,
            Version=version,Usr_Id=master.Usr_Id,Generated_At=generated,Template_Version="salary-v1",
            Output_Format="html+xlsx",Total=totals.Salary,Excluded=totals.Excluded };
        snapshot.Display_Data=JsonSerializer.Serialize(new {
            branch=master.BrCode,society,office=officeName,officeId=office,calculation=master.Demand_Id,version,
            calculation_date=DateOnly.FromDateTime(calc),due_date=DateOnly.FromDateTime(due),
            generated,operatorId=master.Usr_Id,columns=Columns,members=identities,exclusions=excluded,totals=sums,
            components=lines.Select(l=>new {l.Id,l.Mem_Id,l.Demand_Type,l.Stop_Demand,l.Total_Demand,
                l.Loan_Id,l.Loan_Prl_Current,l.Loan_Prl_Arrear,l.Loan_Int_Current,l.Loan_Int_Arrear,
                l.Loan_PI_Current,l.Loan_PI_Arrear,l.Deposit_Id,l.Deposit_Current,l.Deposit_Arrear,
                l.Deposit_PI_Current,l.Deposit_PI_Arrear,l.TD_Id,l.RD_Demand,l.RD_PI_Calc,l.RD_PI_Arrear,
                l.Debtor_Led_Id,l.Debtor_Current,l.Debtor_Arrear,
                projected=l.Demand_Type=="L"?estimates.GetValueOrDefault(l.Loan_Id):0})
        });
        string[] headings=[Title,$"{society} · Branch {master.BrCode} · {officeName} ({office})",
            $"Calculation {master.Demand_Id} · Version {version} · Calculated {calc:dd-MM-yyyy} · Due {due:dd-MM-yyyy}",
            $"Generated {generated:dd-MM-yyyy HH:mm:ss} UTC · Operator {master.Usr_Id} · {rows.Count} {(rows.Count==1?"member":"members")} · INR",
            "¹ Projected loan interest and penalty are included in deductions. Do not add this column again."];
        snapshot.Rendered_Copy=Render(headings,rows,new("","", "Office total",sums));
        return snapshot;
    }

    private static byte[] Render(string[] headings,List<Row> rows,Row total)
    {
        static string Escape(string text)=>WebUtility.HtmlEncode(text);
        var html=new StringBuilder("""
            <!doctype html><html lang="en"><meta charset="utf-8">
            <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'">
            <title>Preliminary salary demand</title>
            <style>
            @page {size:A4 landscape;margin:10mm}
            body{font:13px/1.45 system-ui,sans-serif;color:#182f43;background:white;margin:16px}
            h1{font-size:1.7em;margin:0} .identity th{text-align:left;border:0;padding:0;color:inherit;font-weight:400} p{margin:.25em 0} table{margin-top:1rem;border-collapse:collapse;width:100%;font-size:.9em}
            th,td{padding:.48em;border-bottom:1px solid #cdd8e1;text-align:left;overflow-wrap:anywhere}
            th{color:#114b51;border-block:2px solid #126963} td:nth-child(n+4),th:nth-child(n+4){text-align:right;font-variant-numeric:tabular-nums}
            td:nth-child(n+4){white-space:nowrap} tr{break-inside:avoid} tfoot{font-weight:bold;display:table-row-group}
            tfoot td{border-top:2px solid #126963} @media print{body{margin:0;font-size:10pt}table{font-size:8pt}}
            </style><body>
            """);
        XNamespace ns="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var data=new XElement(ns+"sheetData");
        var merges=new XElement(ns+"mergeCells");
        int index=0;
        XElement Next()
        {
            var row=new XElement(ns+"row",new XAttribute("r",++index));
            data.Add(row);
            return row;
        }
        string Address(int col)=>$"{(char)('A'+col)}{index}";
        XElement Text(int col,string text,int style)=>new(ns+"c",new XAttribute("r",Address(col)),
            new XAttribute("t","inlineStr"),new XAttribute("s",style),
            new XElement(ns+"is",new XElement(ns+"t",new XAttribute(XNamespace.Xml+"space","preserve"),
                System.Text.RegularExpressions.Regex.Replace(text,@"_x[0-9a-fA-F]{4}_",m=>"_x005F_"+m.Value[1..]))));
        html.Append($"<table><thead><tr class='identity'><th colspan='{Columns.Length}'>");
        foreach(var heading in headings)
        {
            var tag=index==0?"h1":"p";
            html.Append($"<{tag}>{Escape(heading)}</{tag}>");
            Next().Add(Text(0,heading,6));
            merges.Add(new XElement(ns+"mergeCell",new XAttribute("ref",$"A{index}:K{index}")));
        }
        html.Append("</th></tr><tr>");
        var headers=Next();
        for(int i=0;i<Columns.Length;i++)
        {
            headers.Add(Text(i,Columns[i],1));
            html.Append($"<th>{Escape(Columns[i])}</th>");
        }
        html.Append("</tr></thead><tbody>");
        foreach(var row in rows.Append(total))
        {
            bool last=ReferenceEquals(row,total);
            if (last) html.Append("</tbody><tfoot>");
            html.Append("<tr>");
            var cells=Next();
            string[] fields=[row.Employee,row.Number,row.Name];
            for(int i=0;i<fields.Length;i++)
            {
                cells.Add(Text(i,fields[i],last?1:2));
                html.Append($"<td>{Escape(fields[i])}</td>");
            }
            for(int i=0;i<row.Amounts.Length;i++)
            {
                var value=row.Amounts[i];
                cells.Add(new XElement(ns+"c",new XAttribute("r",Address(i+3)),new XAttribute("s",last?4:3),new XElement(ns+"v",value)));
                html.Append($"<td>{value.ToString("N2",Culture)}</td>");
            }
            html.Append("</tr>");
        }
        html.Append("</tfoot></table></body></html>");
        var sheet=new XElement(ns+"worksheet",
            new XElement(ns+"sheetPr",new XElement(ns+"pageSetUpPr",new XAttribute("fitToPage",1))),
            new XElement(ns+"cols",Enumerable.Range(1,Columns.Length).Select(i=>
            new XElement(ns+"col",new XAttribute("min",i),new XAttribute("max",i),
                new XAttribute("width",i==3?34:18),new XAttribute("customWidth",1)))),data,merges,
            new XElement(ns+"pageSetup",new XAttribute("orientation","landscape"),new XAttribute("fitToWidth",1),new XAttribute("fitToHeight",0)));
        using var buffer=new MemoryStream();
        using(var zip=new ZipArchive(buffer,ZipArchiveMode.Create,true))
        {
            void Add(string name,byte[] content)
            {
                using var stream=zip.CreateEntry(name).Open();
                stream.Write(content);
            }
            Add("list.html",Encoding.UTF8.GetBytes(html.ToString()));
            Add("list.xlsx",SingleSheetWorkbook.CreateStyled("Salary demand",sheet.ToString(SaveOptions.DisableFormatting),
                SingleSheetWorkbook.Styles(),"$1:$6"));
        }
        return buffer.ToArray();
    }

    public static byte[] Read(byte[] bundle,bool excel)
    {
        using var archive=new ZipArchive(new MemoryStream(bundle),ZipArchiveMode.Read);
        using var file=(archive.GetEntry(excel?"list.xlsx":"list.html") ?? throw new InvalidDataException()).Open();
        using var bytes=new MemoryStream();
        file.CopyTo(bytes);
        return bytes.ToArray();
    }
}

public partial class EcsDemandHandler
{
    public Task<List<SalaryListVM>> SalaryListsAsync(string branch) =>
        _unitOfWork.FinalDemand.SalaryListsAsync(branch);

    public async Task<byte[]?> SalaryCopyAsync(string branch,decimal id,decimal office,long version,bool excel)
    {
        var bytes=await _unitOfWork.FinalDemand.SalaryCopyAsync(branch,id,office,version);
        return bytes==null ? null : EcsSalaryList.Read(bytes,excel);
    }

    public async Task<EcsDemandResultVM> ConfirmDispatchAsync(SalaryDispatchVM request,EcsUserContextVM ctx)
    {
        if (ctx.UsrId<=0 || string.IsNullOrWhiteSpace(request.Evidence) || request.Evidence.Length>500)
            return Fail("Enter the dispatch reference or evidence (up to 500 characters).");
        _unitOfWork.BeginTransaction();
        try
        {
            await _unitOfWork.MemberDepositPayment.LockAsync(ctx.BrCode);
            var master=await _unitOfWork.EcsDemand.GetMasterForUpdateAsync(request.DemandId,ctx.BrCode);
            var offices=await _unitOfWork.EcsDemand.GetStatusRowsForUpdateAsync(request.DemandId,ctx.BrCode);
            var matches=offices.Where(o=>o.Office_Id==request.OfficeId).ToList();
            if (!await AutomaticAsync(ctx.BrCode,ctx.CurrentDate) ||
                master is not { Ecs41_Origin:"preliminary", Voc_Status:"V", IsDemandUpdated:false } ||
                master.Ecs41_Version!=request.Version || matches.Count!=1 || matches[0].Ecs41_Version!=request.Version ||
                !await _unitOfWork.FinalDemand.CanDispatchAsync(ctx.BrCode,request.DemandId,request.OfficeId,request.Version))
            {
                _unitOfWork.RollBack();
                return Fail("This list is historical, missing or already confirmed. Refresh the list.");
            }
            _unitOfWork.FinalDemand.Stage(new[]{new Ecs41Dispatch {
                BrCode=ctx.BrCode,Demand_Id=request.DemandId,Office_Id=request.OfficeId,Version=request.Version,
                Dispatched_At=DateTime.SpecifyKind(DateTime.UtcNow,DateTimeKind.Unspecified),
                Usr_Id=ctx.UsrId,Evidence=request.Evidence.Trim()
            }});
            await _unitOfWork.CompleteAsync();
            _unitOfWork.CommitTransaction();
            return new() {Success=true,DemandId=request.DemandId,Message="Dispatch recorded."};
        }
        catch
        {
            _unitOfWork.RollBack();
            throw;
        }
    }
}
