using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.Repository
{
    public class LoanROITemplateRepository :Repository<Loan_Roi_Template>, ILoanROITemplateRepository
    {
        public CSISContext CSISContext => (CSISContext)Context;
        public LoanROITemplateRepository(DbContext context) : base(context)
        {
        }

        public async Task<List<Loan_Roi_Template>> GetLoanRateOfInterestListAsync(long schemeId)
        {
            List<Loan_Roi_Template> items = new List<Loan_Roi_Template>();
            try
            {
                var data = await CSISContext.Loan_Roi_Template.Where(x=> x.Scheme_Id == schemeId && x.RoiTemplate_Delete == false).OrderBy(x=> x.Roi_Id).ToListAsync();
                if (data != null)
                {
                    items = data;
                }
            }
            catch (Exception ex)
            {
                new InvalidOperationException(ex.Message + " Something went wrong! Loan rate of interest items not found");
            }
            return items;
        }

        public  async Task<bool> AddLoanROIAsync(Loan_Roi_Template roiTemplate)
        {
            bool result = false;
            try
            {
                decimal maxId = await CSISContext.Loan_Roi_Template.MaxAsync(x => (decimal?)x.Roi_Id) ?? 0;
                maxId++;
                roiTemplate.Roi_Id = maxId;
                await AddAsync(roiTemplate);
                result = true;
            }
            catch (Exception ex)
            {
                result = false;
                throw new InvalidOperationException(ex.Message + " Something went wrong! Loan rate of interest template not saved");
            }

            return result;
        }

        public async Task<bool> EditLoanROIAsync(Loan_Roi_Template roiTemplate)
        {
            bool result = false;
            try
            {
                await EditAsync(roiTemplate);
                result = true;
            }
            catch (Exception ex)
            {
                result = false;
                throw new InvalidOperationException(ex.Message + " Something went wrong! An error occurred while modify the Loan rate of interest template");
            }
            return result;
        }

        public Task<Loan_Roi_Template?> GetLoanTemplateForUpdateAsync(decimal roiId, string brCode)
        {
            // Serialize maintenance of this row until the handler commits its check and change.
            return CSISContext.Loan_Roi_Template.FromSqlInterpolated($"""
                SELECT * FROM loan_roi_template
                WHERE roi_id = {roiId} AND brcode = {brCode}
                    AND agency = 'S' AND NOT roitemplate_delete
                FOR UPDATE
                """).FirstOrDefaultAsync();
        }

        public async Task<bool> IsLoanTemplateAssignedAsync(Loan_Roi_Template template)
        {
            var branch = template.BrCode;
            var start = template.Wef.Date;
            var end = await (from t in CSISContext.Loan_Roi_Template
                             where t.BrCode == branch && t.Scheme_Id == template.Scheme_Id
                                 && t.Agency == template.Agency && !t.RoiTemplate_Delete && t.Wef.Date > start
                             select (DateTime?)t.Wef).MinAsync();
            end = end?.Date;
            var isDepositLoanMargin = await (from s in CSISContext.Loan_Schemes
                                             where s.BrCode == branch && s.Scheme_Id == template.Scheme_Id
                                                 && (s.Loan_Type == 3 || s.Loan_Type == 4)
                                             select s.Scheme_Id).AnyAsync();

            // Legacy loans have no source-template FK: check both the effective window and
            // the saved ROI/penal pair. A loan on the same day with different rates must not
            // prevent removal of an unused zero-rate template. FD/RD templates are margins
            // added to deposit interest, so conservatively use the date window for those.
            // Equal-WEF templates share a window because legacy selectors have no stable tie-break.
            // Closed loans still count: their historical rates must remain protected.
            if (await (from l in CSISContext.Loan_Master
                       where l.BrCode == branch && l.Scheme_Id == template.Scheme_Id && !l.Loan_Delete
                           && (isDepositLoanMargin || (l.Roi == template.Roi && l.Pi == template.Pi))
                           && l.San_Date >= start && (end == null || l.San_Date < end)
                       select l.Loan_Id).AnyAsync()) return true;

            if (await (from r in CSISContext.Loan_Roi
                       join l in CSISContext.Loan_Master on r.Loan_Id equals l.Loan_Id
                       where r.BrCode == branch && l.BrCode == branch && l.Scheme_Id == template.Scheme_Id
                           && !l.Loan_Delete && !r.Loanroi_Delete && r.Agency == template.Agency
                           && (isDepositLoanMargin || (r.Roi == template.Roi && r.Pi == template.Pi))
                           && r.Roi_Wef >= start && (end == null || r.Roi_Wef < end)
                       select r.Roi_Id).AnyAsync()) return true;

            return await (from s in CSISContext.Loan_Sanction
                          where s.BrCode == branch && s.Scheme_Id == template.Scheme_Id && !s.LoanSanction_Delete
                              && (isDepositLoanMargin || (s.RateOfInterest == template.Roi && s.PenalRate == template.Pi))
                              && s.SanctionDate.HasValue && s.SanctionDate.Value >= start
                              && (end == null || s.SanctionDate.Value < end)
                          select s.LoanSanction_Id).AnyAsync();
        }

        public async Task<LoanROIAndPIVM> GetLoanROIAndPIFromTemplateAsync(long schemeId, string agency, DateTime wef)
        {
            LoanROIAndPIVM roi = new LoanROIAndPIVM();
            try
            {
                /// sample 1 linq
                //var maxWef = CSISContext.Loan_Roi_Template
                //.Where(t => t.Wef.Date <= wef.Date &&
                //            t.Agency == agency &&
                //            t.Scheme_Id == schemeId &&
                //            t.RoiTemplate_Delete == false)
                //.Max(t => (DateTime?)t.Wef);

                //var roi1 = CSISContext.Loan_Roi_Template
                //    .Where(t => t.Wef == maxWef &&
                //                t.Agency == agency &&
                //                t.Scheme_Id == schemeId &&
                //                t.RoiTemplate_Delete == false)
                //    .Select(t => new LoanROIAndPIVM
                //    {
                //        Roi = t.Roi,
                //        Pi = t.Pi
                //    })
                //    .FirstOrDefault();

                /// sample 2 linq
                var roi1 = await CSISContext.Loan_Roi_Template
                    .Where(t => t.Wef.Date == CSISContext.Loan_Roi_Template
                        .Where(t => t.Wef.Date <= wef.Date &&
                                    t.Agency == agency &&
                                    t.Scheme_Id == schemeId &&
                                    t.RoiTemplate_Delete == false)
                        .Max(t => (DateTime?)t.Wef.Date) &&
                                t.Agency == agency &&
                                t.Scheme_Id == schemeId &&
                                t.RoiTemplate_Delete == false)
                    .Select(t => new LoanROIAndPIVM
                    {
                        Roi = t.Roi,
                        Pi = t.Pi
                    })
                    .FirstOrDefaultAsync();
                if (roi1 != null) roi = roi1; // as LoanROIAndPIVM;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(ex.Message + " Something went wrong! An error occurred while fetching Loan rate of interest from template");
            }
            return roi;
        }

        public async Task<LoanROIAndPIVM> GetLoanROIAndPIFromTemplateAsync(long schemeId, string agency, DateTime wef , string brCode)
        {
            LoanROIAndPIVM roi = new LoanROIAndPIVM();
            try
            {
                /// sample 2 linq
                var roi1 = await CSISContext.Loan_Roi_Template
                    .Where(t => t.Wef.Date == CSISContext.Loan_Roi_Template
                        .Where(t => t.Wef.Date <= wef.Date &&
                                    t.Agency == agency &&
                                    t.Scheme_Id == schemeId &&
                                    t.RoiTemplate_Delete == false &&
                                    t.BrCode == brCode )
                        .Max(t => (DateTime?)t.Wef.Date) &&
                                t.Agency == agency &&
                                t.Scheme_Id == schemeId &&
                                t.RoiTemplate_Delete == false)
                    .Select(t => new LoanROIAndPIVM
                    {
                        Roi = t.Roi,
                        Pi = t.Pi
                    })
                    .FirstOrDefaultAsync();
                if (roi1 != null) roi = roi1; // as LoanROIAndPIVM;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(ex.Message + " Something went wrong! An error occurred while fetching Loan rate of interest from template");
            }
            return roi;
        }

        public async Task<List<Loan_Roi_Template>> GetLoanRateOfInterestTemplateList(long schemeId,string brCode)
        {
            // Scheme 0 is the all-products view on the template maintenance page.
            return await CSISContext.Loan_Roi_Template
                .Where(x => (schemeId == 0 || x.Scheme_Id == schemeId)
                    && !x.RoiTemplate_Delete && x.BrCode == brCode && x.Agency == "S")
                .OrderBy(x => x.Wef)
                .ThenBy(x => x.Roi_Id)
                .ToListAsync();
        }
    }
}
