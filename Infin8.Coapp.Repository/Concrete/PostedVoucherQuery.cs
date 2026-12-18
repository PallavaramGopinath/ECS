using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Microsoft.EntityFrameworkCore;

namespace Infin8.Coapp.Repository;

internal static class PostedVoucherQuery
{
    internal static Task<PostedVoucherPrintVM?> ReadAsync(CSISContext db, IQueryable<Fin_Voucher> headers,
        IQueryable<Fin_Voucher_Trn> lines, decimal vocId, string brCode)
    {
        return (from v in headers.AsNoTracking().AsSingleQuery()
                join m in db.mem_master.Where(m => m.brcode == brCode) on v.Mem_Id equals m.mem_id into members
                from member in members.DefaultIfEmpty()
                where v.Voc_Id == vocId && v.BrCode == brCode && !v.Voc_Delete && v.Voc_Status == "V"
                select new PostedVoucherPrintVM
                {
                    Voc_Id = v.Voc_Id, Voc_No = v.Voc_No, Voc_Type = v.Voc_Type, brCode = v.BrCode, Voc_Date = v.Voc_Date, Amount = v.Voc_Amt,
                    Voc_Rpt_No = v.Voc_Rpt_No, Voc_Pmt_No = v.Voc_Pmt_No, Voc_Narration = v.Voc_Narration,
                    Member = member == null ? null : member.memberno + " " + member.membername,
                    Transactions = (from t in lines
                                    join l in db.Fin_Ledger.Where(l => l.BrCode == brCode) on t.Led_Id equals l.Led_Id into ledgers
                                    from ledger in ledgers.DefaultIfEmpty()
                                    where t.Voc_Id == v.Voc_Id && t.BrCode == brCode && !t.FinVocTr_Delete && t.Voc_Status == "V"
                                    orderby t.Voc_Trn_Id
                                    select new DtoVoucherTrn
                                    {
                                        Voc_Trn_Id = t.Voc_Trn_Id, Voc_Trn_Type = t.Voc_Trn_Type, Led_Id = t.Led_Id, Led_Name = ledger.Led_Name,
                                        Voc_Narr = t.Voc_Narr, Voc_Rpt = t.Voc_Rpt, Voc_Pmt = t.Voc_Pmt, Status = t.Status
                                    }).ToList(),
                    BankReferences = (from b in db.Fin_Voucher_Bank
                                      where b.Voc_Id == v.Voc_Id && b.BrCode == brCode && !b.Fvb_Delete && b.Voc_Status == "V"
                                      orderby b.Fvb_Id
                                      select new PostedVoucherBankReference
                                      {
                                          LedId = b.Led_Id, BankName = b.Fvb_Bank_Name, Amount = b.Fvb_Amount,
                                          BankMode = b.Fvb_Bank_Mode,
                                          ChequeNo = b.Fvb_Cheque_No, ChequeDate = b.Fvb_Cheque_Date,
                                          IsReceipt = v.Voc_Type != 14 && v.Voc_Type != 2 && b.Fvb_Bank_Mode == "C"
                                      }).ToList()
                }).SingleOrDefaultAsync();
    }
}
