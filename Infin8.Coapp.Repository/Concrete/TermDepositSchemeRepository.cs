using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Utility;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.Repository
{
    public class TermDepositSchemeRepository : Repository<TermDeposit_Schemes>, ITermDepositSchemeRepository
    {
        public CSISContext CSISContext => (CSISContext)Context;
        public TermDepositSchemeRepository(DbContext context) : base(context)
        {
        }

        public async Task<List<TermDeposit_Schemes>> AddTermDepositSchemeAsync(TermDeposit_Schemes termDepositScheme)
        {
            List<TermDeposit_Schemes> schemes = new();
            try
            {
                string brCode = termDepositScheme.BrCode ?? throw new InvalidOperationException("Scheme BrCode is required.");
                long maxId = await CSISContext.TermDeposit_Schemes.Where(x => x.BrCode == brCode)
                    .MaxAsync(x => (long?)x.TDScheme_Id) ?? 0;
                termDepositScheme.TDScheme_Id = decimal.ToInt64(BranchScopedId.Next(brCode, maxId));
                await AddAsync(termDepositScheme);
                await CSISContext.SaveChangesAsync();
                var query = CSISContext.TermDeposit_Schemes.Where(x=> x.BrCode == termDepositScheme.BrCode ).ToList();
                if (query != null && query.Count > 0) schemes = query.ToList();
            }
            catch (Exception ex)
            {
                schemes = new();
                throw new InvalidOperationException(ex.Message + " Something went wrong! Term deposit scheme not saved");
            }
            return schemes;
        }

        public async Task<List<TermDeposit_Schemes>> EditTermDepositSchemeAsync(TermDeposit_Schemes termDepositScheme)
        {
            List<TermDeposit_Schemes> schemes = new();
            try
            {
                await EditAsync(termDepositScheme);
                await CSISContext.SaveChangesAsync();
                var query = CSISContext.TermDeposit_Schemes.Where(x => x.BrCode == termDepositScheme.BrCode).ToList();
                if (query != null && query.Count > 0) schemes = query.ToList();
            }
            catch (Exception ex)
            {
                schemes = new();
                throw new InvalidOperationException(ex.Message + " Something went wrong! Term deposit scheme not deleted");
            }
            return schemes;
        }

        public async Task<List<DropdownItem>> GetTermDepositSchemeTypesAsync()
        {
            List<DropdownItem> schemeList = new List<DropdownItem>();
            try
            {
                schemeList.Add(new DropdownItem { Text = "Fixed Depsoit", Value = "3" });
                schemeList.Add(new DropdownItem {Text="Recurring Deposit",Value="4"});
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(ex.Message + " Something went wrong! error in fetch Term deposit scheme type");
            }
            return  await Task.FromResult(schemeList);
        }

        public async Task<List<TermDeposit_Schemes>> GetTermDepositSchemeListAsync(string brCode)
        {
            List<TermDeposit_Schemes> schemeList = new List<TermDeposit_Schemes>();
            try
            {
                schemeList = await CSISContext.TermDeposit_Schemes.Where(x => x.BrCode == brCode && x.TDScheme_Delete == false).ToListAsync();
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(ex.Message + " Something went wrong! error in fetch Term deposit scheme list");
            }
            return schemeList;
        }

        public async Task<List<DropdownItem>> GetTermDepositSchemeListBySchemeTypeArrayAsync(string[] schemeTypes,string brCode)
        {
            List<DropdownItem> schemeList = new List<DropdownItem>();
            try
            {
                var tdschemeList = await  CSISContext.TermDeposit_Schemes
                .Where(s => schemeTypes.Contains(s.TDSchemeType) && s.BrCode == brCode && s.TDScheme_Delete == false )
                .Select(s => new DropdownItem
                {
                    Value = s.TDScheme_Id.ToString(),
                    Text = s.TDScheme_Name
                }).ToListAsync();

                if (tdschemeList != null && tdschemeList.Count > 0) schemeList = tdschemeList;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(ex.Message + " Something went wrong! An error occurred while fetching Term deposit scheme list");
            }
            return schemeList;
        }

        public async Task<TermDeposit_Schemes> GetTermDepositSchemeByIdAsync(long schemeId)
        {
            return await CSISContext.TermDeposit_Schemes.Where(x => x.TDScheme_Id == schemeId).FirstAsync();
        }

        public async Task<TermDeposit_Schemes?> GetLockerDepositSchemeAsync(string brCode)
        {
            var own = await (from s in CSISContext.TermDeposit_Schemes
                             where s.BrCode == brCode && s.TDSchemeType == LockerStatuses.DepositSchemeType && !s.TDScheme_Delete
                             orderby s.TDScheme_Id
                             select s).AsNoTracking().FirstOrDefaultAsync();
            if (own != null) return own;
            return await (from s in CSISContext.TermDeposit_Schemes
                          where s.TDScheme_Id == LockerStatuses.SharedDepositSchemeId
                          select s).AsNoTracking().FirstOrDefaultAsync();
        }
    }
}
