using Microsoft.EntityFrameworkCore;

namespace Infin8.Coapp.Repository;

public sealed record AccountingMovement(string Product,decimal Member,decimal Account,string Head,
    decimal Id,DateOnly Day,decimal Year,decimal Voucher,decimal Ledger,decimal Increase,decimal Decrease,
    bool Inactive,bool Discontinued);

public sealed partial class EcsFinalDemandRepository
{
    // Start with verified rows, including closed accounts and accounts without a current scheme.
    // Always trace prior decisions even when the current position is exactly zero.
    public Task<List<AccountingMovement>> AccountingMovementsAsync(string branch,DateOnly before,
        decimal[] reviewedLoans,decimal[] reviewedMembers) => db.Database.SqlQuery<AccountingMovement>($"""
        WITH positions AS (
            SELECT 'LOAN' product,coalesce(l.mem_id,0) member,t.loan_id account,x.head,
                t.trn_id id,t.trn_date::date d,t.yr_id yr,t.voc_id voucher,coalesce(x.ledger,0) ledger,
                x.plus_amount::text::numeric inc,x.minus_amount::text::numeric dec_amt,false inactive,
                coalesce(x.head='penal' AND s.pi_application IN (0,1),false) discontinued
            FROM loan_trn t LEFT JOIN loan_master l ON l.brcode=t.brcode AND l.loan_id=t.loan_id
                AND NOT l.loan_delete AND l.voc_status='V'
            LEFT JOIN loan_schemes s ON s.brcode=l.brcode AND s.scheme_id=l.scheme_id
                AND NOT s.scheme_delete AND s.voc_status='V'
            CROSS JOIN LATERAL (VALUES ('principal',t.disb_amt,t.prlcoll_amt,s.prlled_id),
                ('ordinary',t.intcalc_amt,t.intcoll_amt,s.intled_id),('penal',t.picalc_amt,t.picoll_amt,s.piled_id))
                x(head,plus_amount,minus_amount,ledger)
            WHERE t.brcode={branch} AND NOT t.trntr_delete AND t.voc_status='V' AND t.trn_date<{before}
                AND (x.plus_amount<>0 OR x.minus_amount<>0)
            UNION ALL
            SELECT 'D',t.mem_id,t.deposit_id,x.head,t.trn_id,t.trn_date::date,t.yr_id,t.voc_id,coalesce(x.ledger,0),
                x.plus_amount::text::numeric,x.minus_amount::text::numeric,s.is_active IS NOT TRUE,false
            FROM deposit_trn t LEFT JOIN deposit_masters s ON s.brcode=t.brcode AND s.deposit_id=t.deposit_id
            CROSS JOIN LATERAL (VALUES ('principal',t.receipt_amount,t.paid_amount,s.led_id),
                ('ordinary',t.interest_calculated_amount,t.interest_paid_amount,s.interest_led_id),
                ('penal',t.penal_interest_calculated_amount,t.penal_interest_received_amount,s.pi_led_id))
                x(head,plus_amount,minus_amount,ledger)
            WHERE t.brcode={branch} AND t.is_active AND t.trn_date<{before}
                AND (x.plus_amount<>0 OR x.minus_amount<>0)
        ), flagged AS (
            SELECT product,member,account,head FROM positions GROUP BY product,member,account,head
            HAVING sum(inc-dec_amt)<0 OR (bool_or(discontinued OR inactive) AND sum(inc-dec_amt)<>0)
                OR (product='LOAN' AND account=ANY({reviewedLoans}))
                OR (product='D' AND member=ANY({reviewedMembers}))
        )
        SELECT product AS "Product",member AS "Member",account AS "Account",head AS "Head",id AS "Id",
            d AS "Day",yr AS "Year",voucher AS "Voucher",ledger AS "Ledger",inc AS "Increase",dec_amt AS "Decrease",
            inactive AS "Inactive",discontinued AS "Discontinued"
        FROM positions JOIN flagged USING(product,member,account,head) ORDER BY 1,2,3,4,6,5
        """).ToListAsync();
}
