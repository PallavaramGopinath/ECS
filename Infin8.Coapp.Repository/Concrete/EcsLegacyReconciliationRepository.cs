using Microsoft.EntityFrameworkCore;

namespace Infin8.Coapp.Repository;

public sealed record LegacySource(string Branch,string Product,decimal Account,decimal Member,decimal Scheme,
    decimal Ledger,decimal RowId,DateOnly Day,decimal Year,decimal Voucher,decimal Amount,decimal Principal,
    decimal Calculated,decimal Paid,bool Closed,bool Clean,string History);
public sealed record LegacyLeg(string Branch,decimal Voucher,decimal Year,DateOnly Day,decimal LegId,
    decimal Ledger,decimal Debit,decimal Credit,bool Valid,decimal Member=0,decimal Loan=0);
public sealed record LegacyField(string Product,decimal Member,decimal Account,decimal RowId,DateOnly Day,
    string Field,string? Original,string Snapshot);
public sealed record LegacyMovementTrace(string Product,decimal Member,decimal Account,decimal RowId,DateOnly Day,
    decimal Voucher,decimal Year,string Increase,string Decrease,string Head);
public sealed record DemandPin(decimal Demand,decimal Detail,string Field,string? Original,string? CurrentValue,bool Valid);

public sealed partial class EcsFinalDemandRepository
{
    // Full join also detects a pinned field that now looks like exact paise or has disappeared.
    public Task<List<DemandPin>> DemandPinsAsync(string branch) => db.Database.SqlQuery<DemandPin>($"""
        SELECT demand_id AS "Demand",detail_id AS "Detail",field_name AS "Field",
               h.original_value::text AS "Original",p.original_value::text AS "CurrentValue",
               coalesce(p.severity='warning' AND p.settled_legacy AND p.original_value=h.original_value
                   AND p.difference_rupees BETWEEN 0 AND 0.000000001,false) AS "Valid"
        FROM ecs41_legacy_residue h FULL JOIN ecs41_precision_review p USING(brcode,demand_id,detail_id,field_name)
        WHERE brcode={branch} ORDER BY demand_id,detail_id,field_name
        """).ToListAsync();

    // Gather all siblings on each candidate voucher, even accounts whose books already balance.
    // Keep the complete history in the fingerprint, including inactive and later rows.
    public async Task<List<LegacySource>> LegacySourcesAsync(string branch,DateOnly before)
    {
        if(!await db.Database.SqlQueryRaw<bool>("""SELECT current_setting('extra_float_digits')::int>0 AS "Value" """).SingleAsync())
            throw new InvalidOperationException("Round-trip PostgreSQL floating point output is required.");
        return await db.Database.SqlQuery<LegacySource>($"""
            WITH closed_links AS (
              SELECT DISTINCT v.voc_id FROM loan_trn v JOIN loan_master l USING(brcode,loan_id)
              WHERE v.brcode={branch} AND l.isaccountclosed AND v.trn_date<{before}
                AND v.intcalc_amt>0 AND v.prlcoll_amt>0 AND v.intcoll_amt=0
            ), a AS (
              SELECT t.brcode,'TERM' kind,t.td_id account,t.tdtrn_id rid,t.trn_date d,t.yr_id yr,t.voc_id vid,
                 t.interestpaidamount::text::numeric amount,t.depositreceiptamount::text::numeric incoming,
                 t.depositpaidamount::text::numeric outgoing,t.interestcalculatedamount::text::numeric calc,
                 t.interestpaidamount::text::numeric paid,NOT t.td_delete AND t.voc_status='V' ok,
                 encode(sha256(convert_to(to_jsonb(t)::text,'UTF8')),'hex') stamp
              FROM termdeposit_trn t WHERE t.brcode={branch}
              UNION ALL
              SELECT t.brcode,'LOAN',t.loan_id,t.trn_id,t.trn_date,t.yr_id,t.voc_id,
                 CASE WHEN t.intcoll_amt=0 AND t.prlcoll_amt>0 AND t.trn_status='R'
                      THEN t.intcalc_amt ELSE t.intcoll_amt END::text::numeric,
                 t.disb_amt::text::numeric,t.prlcoll_amt::text::numeric,t.intcalc_amt::text::numeric,
                 t.intcoll_amt::text::numeric,NOT t.trntr_delete AND t.voc_status='V',
                 encode(sha256(convert_to(to_jsonb(t)::text,'UTF8')),'hex')
              FROM loan_trn t WHERE t.brcode={branch} AND (EXISTS
                (SELECT FROM loan_master l WHERE l.brcode=t.brcode AND l.loan_id=t.loan_id AND l.isaccountclosed)
                OR t.voc_id IN (SELECT voc_id FROM closed_links))
            ), m AS (
              SELECT t.brcode,'TERM' kind,t.td_id account,t.mem_id member,t.tdscheme_id scheme,
                CASE s.tdschemetype WHEN 'R' THEN 'RD' WHEN 'F' THEN 'FD' ELSE 'TERM' END product,
                s.intled_id ledger,t.accountclosed closed,NULL::date closed_on,
                NOT t.td_delete AND t.voc_status='V' AND NOT s.tdscheme_delete valid,
                jsonb_build_array(t.valuedate,t.maturitydate,t.rateofinterest,t.depositamount,t.maturityamount,
                  t.periodinmonths,t.periodindays,t.renewaltd_id,t.status) contract
              FROM termdeposit_master t LEFT JOIN termdeposit_schemes s USING(brcode,tdscheme_id)
              WHERE t.brcode={branch}
              UNION ALL
              SELECT l.brcode,'LOAN',l.loan_id,l.mem_id,l.scheme_id,'LOAN',s.intled_id,l.isaccountclosed,
                l.accountcloseddate,NOT l.loan_delete AND l.voc_status='V' AND NOT s.scheme_delete AND s.voc_status='V',
                jsonb_build_array(l.roi,l.pi,l.san_amt,l.accountcloseddate,l.loan_status)
              FROM loan_master l LEFT JOIN loan_schemes s USING(brcode,scheme_id) WHERE l.brcode={branch}
            ), candidates AS (
              SELECT kind,account FROM a JOIN m USING(brcode,kind,account)
              WHERE closed AND ok AND d<{before} GROUP BY kind,account HAVING sum(calc-paid)<>0
            ), links AS (
              SELECT DISTINCT vid FROM a JOIN candidates USING(kind,account) WHERE amount<>0 AND ok AND d<{before}
            ), history AS (
              SELECT kind,account,sum(incoming-outgoing) FILTER(WHERE ok AND d<{before}) principal,
                sum(calc) FILTER(WHERE ok AND d<{before}) calculated,sum(paid) FILTER(WHERE ok AND d<{before}) settled,
                max(d) last_day,bool_and(ok IS TRUE AND d<{before} AND incoming>=0 AND outgoing>=0 AND
                  calc>=0 AND paid>=0) clean,string_agg(stamp,',' ORDER BY rid) stamps
              FROM a WHERE (kind,account) IN (SELECT kind,account FROM a JOIN links USING(vid) WHERE amount<>0)
              GROUP BY kind,account
            )
            SELECT a.brcode AS "Branch",coalesce(product,kind) AS "Product",account AS "Account",
              coalesce(member,0) AS "Member",coalesce(scheme,0) AS "Scheme",coalesce(ledger,0) AS "Ledger",
              rid AS "RowId",d::date AS "Day",yr AS "Year",vid AS "Voucher",amount AS "Amount",
              principal AS "Principal",calculated AS "Calculated",settled AS "Paid",coalesce(closed,false) AS "Closed",
              coalesce(valid AND clean AND ok AND last_day=d AND outgoing>0 AND (kind<>'LOAN' OR closed_on=d)
                AND EXISTS(SELECT FROM fin_ledger f WHERE f.brcode=a.brcode AND f.led_id=ledger AND NOT f.led_delete),false) AS "Clean",
              encode(sha256(convert_to(stamps||coalesce(contract::text,''),'UTF8')),'hex') AS "History"
            FROM a JOIN links USING(vid) JOIN history USING(kind,account) LEFT JOIN m USING(brcode,kind,account)
            WHERE amount<>0 AND ok AND d<{before} ORDER BY vid,ledger,kind,account,rid
            """).ToListAsync();
    }

    public Task<List<LegacyLeg>> LegacyLegsAsync(string branch,decimal[] ids) =>
        db.Database.SqlQuery<LegacyLeg>($"""
            SELECT v.brcode AS "Branch",v.voc_id AS "Voucher",v.yr_id AS "Year",v.voc_date::date AS "Day",
                t.voc_trn_id AS "LegId",t.led_id AS "Ledger",ecs41_decimal(t.voc_pmt) AS "Debit",
                ecs41_decimal(t.voc_rpt) AS "Credit",coalesce(NOT v.voc_delete AND NOT t.finvoctr_delete
                AND v.voc_status='V' AND t.voc_status='V' AND v.yr_id=t.yr_id AND EXISTS
                (SELECT FROM fin_yr_master y WHERE y.brcode=v.brcode AND y.yr_id=v.yr_id
                  AND v.voc_date BETWEEN y.from_date AND y.to_date),false) AS "Valid",coalesce(t.mem_id,0) AS "Member",coalesce(t.loan_id,0) AS "Loan"
            FROM fin_voucher v JOIN fin_voucher_trn t USING(brcode,voc_id)
            WHERE v.brcode={branch} AND v.voc_id=ANY({ids}) ORDER BY v.voc_id,t.voc_trn_id
            """).ToListAsync();


    // Keep both sides of the affected accounts, including whole-paise transactions.
    public Task<List<LegacyMovementTrace>> PrecisionTraceAsync(string branch,DateOnly before,
        decimal[] members,decimal[] loans) => db.Database.SqlQuery<LegacyMovementTrace>($"""
            SELECT 'D' AS "Product",mem_id AS "Member",deposit_id AS "Account",trn_id AS "RowId",
                trn_date::date AS "Day",voc_id AS "Voucher",yr_id AS "Year",receipt_amount::text AS "Increase",
                paid_amount::text AS "Decrease",'principal' AS "Head"
            FROM deposit_trn WHERE brcode={branch} AND is_active AND trn_date<{before} AND mem_id=ANY({members})
               AND (receipt_amount<>0 OR paid_amount<>0)
            UNION ALL
            SELECT 'LOAN',0::numeric,loan_id,trn_id,trn_date::date,voc_id,yr_id,x.plus_amount::text,x.minus_amount::text,x.head
            FROM loan_trn CROSS JOIN LATERAL (VALUES ('ordinary',intcalc_amt,intcoll_amt),
                ('principal',disb_amt,prlcoll_amt),('penal',picalc_amt,picoll_amt)) x(head,plus_amount,minus_amount)
            WHERE brcode={branch} AND NOT trntr_delete AND voc_status='V' AND trn_date<{before}
                AND loan_id=ANY({loans}) AND (x.plus_amount<>0 OR x.minus_amount<>0)
            ORDER BY 1,2,3,9,5,4
            """).ToListAsync();

    // Inspect each source before aggregation. Parsing the text also avoids silently reducing
    // a PostgreSQL float to the 15 significant digits of a CLR double-to-decimal cast.
    public Task<List<LegacyField>> LegacyFieldsAsync(string branch,DateOnly before) =>
        db.Database.SqlQuery<LegacyField>($"""
            SELECT 'LOAN' AS "Product",0::numeric AS "Member",loan_id AS "Account",
                trn_id AS "RowId",trn_date::date AS "Day",f.name AS "Field",f.val::text AS "Original",
                encode(sha256(convert_to(to_jsonb(t)::text,'UTF8')),'hex') AS "Snapshot"
            FROM loan_trn t CROSS JOIN LATERAL (VALUES
                ('disb_amt',disb_amt),
                ('prlcoll_amt',prlcoll_amt),
                ('intcalc_amt',intcalc_amt),
                ('intcoll_amt',intcoll_amt),
                ('picalc_amt',picalc_amt),
                ('picoll_amt',picoll_amt)) f(name,val)
            WHERE brcode={branch} AND not trntr_delete and voc_status='V' AND trn_date<{before}
              AND (f.val IS NULL OR f.val::text IN ('Infinity','-Infinity','NaN') OR
                   (f.val<>trunc(f.val) AND f.val::text::numeric<>round(f.val::text::numeric,2)))
            UNION ALL
            SELECT 'D' AS "Product",mem_id AS "Member",deposit_id AS "Account",
                trn_id AS "RowId",trn_date::date AS "Day",f.name AS "Field",f.val::text AS "Original",
                encode(sha256(convert_to(to_jsonb(t)::text,'UTF8')),'hex') AS "Snapshot"
            FROM deposit_trn t CROSS JOIN LATERAL (VALUES
                ('receipt_amount',receipt_amount),
                ('paid_amount',paid_amount),
                ('interest_calculated_amount',interest_calculated_amount),
                ('interest_paid_amount',interest_paid_amount),
                ('penal_interest_calculated_amount',penal_interest_calculated_amount),
                ('penal_interest_received_amount',penal_interest_received_amount)) f(name,val)
            WHERE brcode={branch} AND is_active AND trn_date<{before}
              AND (f.val IS NULL OR f.val::text IN ('Infinity','-Infinity','NaN') OR
                   (f.val<>trunc(f.val) AND f.val::text::numeric<>round(f.val::text::numeric,2)))
            UNION ALL
            SELECT 'TERM' AS "Product",0::numeric AS "Member",td_id AS "Account",
                tdtrn_id AS "RowId",trn_date::date AS "Day",f.name AS "Field",f.val::text AS "Original",
                encode(sha256(convert_to(to_jsonb(t)::text,'UTF8')),'hex') AS "Snapshot"
            FROM termdeposit_trn t CROSS JOIN LATERAL (VALUES
                ('depositreceiptamount',depositreceiptamount),
                ('depositpaidamount',depositpaidamount),
                ('interestcalculatedamount',interestcalculatedamount),
                ('interestpaidamount',interestpaidamount),
                ('penalcalculatedamount',penalcalculatedamount),
                ('penalreceivedamount',penalreceivedamount)) f(name,val)
            WHERE brcode={branch} AND not td_delete and voc_status='V' AND trn_date<{before}
              AND (f.val IS NULL OR f.val::text IN ('Infinity','-Infinity','NaN') OR
                   (f.val<>trunc(f.val) AND f.val::text::numeric<>round(f.val::text::numeric,2)))
            ORDER BY 1,2,3,4,6
            """).ToListAsync();
}

