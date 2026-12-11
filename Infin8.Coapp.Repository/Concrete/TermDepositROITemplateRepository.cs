using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Utility;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.Repository
{
    public class TermDepositROITemplateRepository : Repository<TermDeposit_Roi_Template>, ITermDepositROITemplateRepository
    {
        public CSISContext CSISContext => (CSISContext)Context;
        public TermDepositROITemplateRepository(DbContext context) : base(context)
        {
        }

        public async Task<bool> AddTermDepositROITemplateAsync(TermDeposit_Roi_Template termDepositROITemplate)
        {
            bool result = false;
            try
            {
                decimal maxId = await CSISContext.TermDeposit_Roi_Template.MaxAsync(x => x.Roi_Id);
                maxId++;
                termDepositROITemplate.Roi_Id = maxId;
                await AddAsync(termDepositROITemplate);
                result = true;
            }
            catch (Exception ex)
            {
                result = false;
                throw new InvalidOperationException(ex.Message + " Something went wrong! An error occurred while saving Term deposit scheme");
            }
            return result;
        }

        public async Task<List<TermDeposit_Roi_Template>> AddTermDepositROITemplateList(List<TermDeposit_Roi_Template> termDepositList)
        {
            List<TermDeposit_Roi_Template> roiList = new();
            long schemeId = termDepositList.Select(x=> x.TDScheme_Id).FirstOrDefault();
            try
            {
                decimal maxId = await CSISContext.TermDeposit_Roi_Template.MaxAsync(x => x.Roi_Id);
                maxId++;
                foreach(var td in termDepositList)
                {
                    td.Roi_Id = maxId;
                    maxId++;
                }
                await CSISContext.TermDeposit_Roi_Template.AddRangeAsync(termDepositList);
                await CSISContext.SaveChangesAsync();
                var query = await CSISContext.TermDeposit_Roi_Template.Where(x => x.TDScheme_Id == schemeId).ToListAsync();
                if (query != null && query.Count > 0) roiList = query.ToList();
            }
            catch (Exception)
            {
                roiList = new();
            }
            return roiList;
        }

        public async Task<List<TermDeposit_Roi_Template>> EditTermDepositROITemplateAsync(TermDeposit_Roi_Template termDepositROITemplate)
        {
            var current = await CSISContext.TermDeposit_Roi_Template.FromSqlInterpolated($"""
                SELECT * FROM termdeposit_roi_template
                WHERE roi_id = {termDepositROITemplate.Roi_Id} AND brcode = {termDepositROITemplate.BrCode}
                FOR UPDATE
                """).FirstOrDefaultAsync();
            if (current == null)
                throw new RoiTemplateMaintenanceException("Interest template not found. Reload the list.");

            if (termDepositROITemplate.TDRoi_Delete && !current.TDRoi_Delete)
            {
                if (current.TDScheme_Id != termDepositROITemplate.TDScheme_Id || current.Wef != termDepositROITemplate.Wef
                    || current.PeriodType != termDepositROITemplate.PeriodType
                    || current.PeriodBegin != termDepositROITemplate.PeriodBegin || current.PeriodEnd != termDepositROITemplate.PeriodEnd
                    || current.Roi != termDepositROITemplate.Roi || current.PenalRateForRD != termDepositROITemplate.PenalRateForRD)
                    throw new RoiTemplateMaintenanceException("This interest template has changed. Reload the list before deleting it.");

                // Check the stored row, never the rates or scheme supplied in the request.
                if (await IsTermDepositRoiTemplateAssignedAsync(current))
                    throw new RoiTemplateMaintenanceException("This interest template is assigned to a deposit account and cannot be deleted.");

                // Deletion changes only the flag and audit fields; preserve the original rates and band.
                current.TDRoi_Delete = true;
            }
            else
            {
                current.TDScheme_Id = termDepositROITemplate.TDScheme_Id;
                current.TDHolderType = termDepositROITemplate.TDHolderType;
                current.Wef = termDepositROITemplate.Wef;
                current.Roi = termDepositROITemplate.Roi;
                current.PeriodType = termDepositROITemplate.PeriodType;
                current.PeriodBegin = termDepositROITemplate.PeriodBegin;
                current.PeriodEnd = termDepositROITemplate.PeriodEnd;
                current.PenalRateForRD = termDepositROITemplate.PenalRateForRD;
                current.TDRoi_Delete = termDepositROITemplate.TDRoi_Delete;
            }
            current.Usr_Id = termDepositROITemplate.Usr_Id;
            current.Yr_Id = termDepositROITemplate.Yr_Id;
            // The handler owns SaveChanges and the surrounding transaction.
            return await CSISContext.TermDeposit_Roi_Template
                .Where(t => t.BrCode == current.BrCode && t.TDScheme_Id == current.TDScheme_Id)
                .OrderBy(t => t.Wef).ThenBy(t => t.Roi_Id).ToListAsync();
        }

        public async Task<bool> IsTermDepositRoiTemplateAssignedAsync(TermDeposit_Roi_Template template)
        {
            var branch = template.BrCode;
            var periodType = template.PeriodType?.Trim().ToUpperInvariant();
            var start = template.Wef.Date;
            if (periodType != "D" && periodType != "M") return false;

            // Deposit masters store the contracted rate, not the source template ID. Match
            // the scheme, value date, applicable day/month band and saved interest rate.
            // Holder type is ignored by the existing selectors. Closed/renewed accounts count.
            // A newer row supersedes this one only for the particular account's period;
            // an update to another band must not make a used template appear unused.
            return await (from d in CSISContext.TermDeposit_Master
                          where d.BrCode == branch && !d.TD_Delete && d.TDScheme_Id == template.TDScheme_Id
                              && d.ValueDate >= start && d.RateOfInterest == template.Roi
                              && ((periodType == "M" && d.PeriodInMonths > 0
                                      && template.PeriodBegin <= d.PeriodInMonths && d.PeriodInMonths <= template.PeriodEnd)
                                  || (periodType == "D" && d.PeriodInDays > 0
                                      && template.PeriodBegin <= d.PeriodInDays && d.PeriodInDays <= template.PeriodEnd))
                              && !(from next in CSISContext.TermDeposit_Roi_Template
                                   where next.BrCode == branch && !next.TDRoi_Delete && next.TDScheme_Id == template.TDScheme_Id
                                       && next.PeriodType != null && next.PeriodType.Trim().ToUpper() == periodType
                                       && next.Wef.Date > start && next.Wef.Date <= d.ValueDate.Date
                                       && ((periodType == "M" && next.PeriodBegin <= d.PeriodInMonths && d.PeriodInMonths <= next.PeriodEnd)
                                           || (periodType == "D" && next.PeriodBegin <= d.PeriodInDays && d.PeriodInDays <= next.PeriodEnd))
                                   select next.Roi_Id).Any()
                          select d.TD_Id).AnyAsync();
        }

        public async Task<List<TDRateOfInterstDto>> GetTermDepositROITemplateListAsync(string[] tdSchemeTypeList)
        {
            List<TDRateOfInterstDto> result = new List<TDRateOfInterstDto>();
            try
            {
                var roiList = await (from roi in CSISContext.TermDeposit_Roi_Template
                               join scheme in CSISContext.TermDeposit_Schemes on roi.TDScheme_Id equals scheme.TDScheme_Id
                               where tdSchemeTypeList.Contains(scheme.TDSchemeType) && roi.TDRoi_Delete == false
                               orderby roi.TDScheme_Id, roi.Wef, roi.PeriodType, roi.PeriodBegin
                               select new TDRateOfInterstDto
                               {
                                   Roi_Id = roi.Roi_Id,
                                   TDScheme_Id = roi.TDScheme_Id,
                                   TDScheme_Name = scheme.TDScheme_Name,
                                   Wef = (DateTime)roi.Wef,
                                   PeriodType = roi.PeriodType,
                                   PeriodBegin = roi.PeriodBegin,
                                   PeriodEnd = roi.PeriodEnd,
                                   Roi = roi.Roi,
                                   PenalRateForRD = roi.PenalRateForRD
                               }).ToListAsync();
                if (roiList != null && roiList.Count > 0) result = roiList;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(ex.Message + " Something went wrong! An error occurred while fetching Termdeposit rate of interst list");
            }
            return result;
        }

        public async Task<double> GetROIForTermDepositAsync(DateTime depositDate, long schemeId, int prdInMonths, int prdInDays, string brCode)
        {
            double rateOfInterest = 0;
            try
            {
                #region linq with sub-query
                //if(prdInMonths >0)
                //{
                //    var roi = await (from roiTemplate in CSISContext.TermDeposit_Roi_Template
                //                     where roiTemplate.TDRoi_Delete == false
                //                           && roiTemplate.Wef <= depositDate
                //                           && roiTemplate.PeriodEnd >= prdInMonths
                //                           && roiTemplate.PeriodBegin <= prdInMonths
                //                           && roiTemplate.PeriodType == "M"
                //                           && roiTemplate.TDScheme_Id == schemeId
                //                           && roiTemplate.Wef == (from subTemplate in CSISContext.TermDeposit_Roi_Template
                //                                                  where subTemplate.TDRoi_Delete == false
                //                                                        && subTemplate.Wef <= depositDate
                //                                                        && subTemplate.PeriodEnd >= prdInMonths
                //                                                        && subTemplate.PeriodBegin <= prdInMonths
                //                                                        && subTemplate.PeriodType == "M"
                //                                                        && subTemplate.TDScheme_Id == schemeId
                //                                                  select subTemplate.Wef).Max()
                //                     select roiTemplate.Roi).FirstOrDefaultAsync();
                //    if (roi > 0) rateOfInterest = roi;
                //}
                //if (prdInDays > 0)
                //{
                //    var roi = await (from roiTemplate in CSISContext.TermDeposit_Roi_Template
                //                     where roiTemplate.TDRoi_Delete == false
                //                           && roiTemplate.Wef <= depositDate
                //                           && roiTemplate.PeriodEnd >= prdInDays
                //                           && roiTemplate.PeriodBegin <= prdInDays
                //                           && roiTemplate.PeriodType == "D"
                //                           && roiTemplate.TDScheme_Id == schemeId
                //                           && roiTemplate.Wef == (from subTemplate in CSISContext.TermDeposit_Roi_Template
                //                                                  where subTemplate.TDRoi_Delete == false
                //                                                        && subTemplate.Wef <= depositDate
                //                                                        && subTemplate.PeriodEnd >= prdInDays
                //                                                        && subTemplate.PeriodBegin <= prdInDays
                //                                                        && subTemplate.PeriodType == "M"
                //                                                        && subTemplate.TDScheme_Id == schemeId
                //                                                  select subTemplate.Wef).Max()
                //                     select roiTemplate.Roi).FirstOrDefaultAsync();
                //    if (roi > 0) rateOfInterest = roi;
                //}
                #endregion 

                if (prdInMonths > 0)
                {
                    // LINQ query for PeriodType = 'M'
                    var maxWefDate = await CSISContext.TermDeposit_Roi_Template
                        .Where(t => t.TDRoi_Delete == false
                                    && t.Wef <= depositDate
                                    && t.PeriodEnd >= prdInMonths
                                    && t.PeriodBegin <= prdInMonths
                                    && t.PeriodType == "M"
                                    && t.TDScheme_Id == schemeId
                                    && t.BrCode == brCode )
                        .MaxAsync(t => (DateTime?)t.Wef);

                    if (maxWefDate.HasValue)
                    {
                        var roi = await CSISContext.TermDeposit_Roi_Template
                            .Where(t => t.TDRoi_Delete == false
                                        && t.Wef <= depositDate
                                        && t.PeriodEnd >= prdInMonths
                                        && t.PeriodBegin <= prdInMonths
                                        && t.PeriodType == "M"
                                        && t.TDScheme_Id == schemeId
                                        && t.Wef == maxWefDate.Value
                                        && t.BrCode == brCode)
                            .Select(t => t.Roi)
                            .FirstOrDefaultAsync();
                        if (roi >0) rateOfInterest = roi;
                    }
                }

                if (prdInDays > 0)
                {
                    // LINQ query for PeriodType = 'D'
                    var maxWefDate = await CSISContext.TermDeposit_Roi_Template
                        .Where(t => t.TDRoi_Delete == false
                                    && t.Wef <= depositDate
                                    && t.PeriodEnd >= prdInDays
                                    && t.PeriodBegin <= prdInDays
                                    && t.PeriodType == "D"
                                    && t.TDScheme_Id == schemeId
                                    && t.BrCode == brCode )
                        .MaxAsync(t => (DateTime?)t.Wef);

                    if (maxWefDate.HasValue)
                    {
                        var roi = await CSISContext.TermDeposit_Roi_Template
                            .Where(t => t.TDRoi_Delete == false
                                        && t.Wef <= depositDate
                                        && t.PeriodEnd >= prdInDays
                                        && t.PeriodBegin <= prdInDays
                                        && t.PeriodType == "D"
                                        && t.TDScheme_Id == schemeId
                                        && t.Wef == maxWefDate.Value
                                        && t.BrCode == brCode)
                            .Select(t => t.Roi)
                            .FirstOrDefaultAsync();
                        if (roi > 0) rateOfInterest = roi;
                    }
                }
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(ex.Message + " Something went wrong! An error occurred while fetching Termdeposit rate of interst");
            }
            return rateOfInterest;
        }

        public async Task<double> GetPIForRDAsync(DateTime depositDate, long schemeId, int prdInMonths, string brCode)
        {
            double piRate = 0;
            try
            {
                var roi = await (from roiTemplate in CSISContext.TermDeposit_Roi_Template
                           where roiTemplate.TDRoi_Delete == false
                                 && roiTemplate.Wef <= depositDate
                                 && roiTemplate.PeriodEnd >= prdInMonths
                                 && roiTemplate.PeriodBegin <= prdInMonths
                                 && roiTemplate.PeriodType == "M"
                                 && roiTemplate.TDScheme_Id == schemeId
                                 && roiTemplate.Wef == (from subTemplate in CSISContext.TermDeposit_Roi_Template
                                                        where subTemplate.TDRoi_Delete == false
                                                              && subTemplate.Wef <= depositDate
                                                              && subTemplate.PeriodEnd >= prdInMonths
                                                              && subTemplate.PeriodBegin <= prdInMonths
                                                              && subTemplate.PeriodType == "M"
                                                              && subTemplate.TDScheme_Id == schemeId
                                                              && subTemplate.BrCode == brCode
                                                        select subTemplate.Wef).Max()
                           select roiTemplate.PenalRateForRD).FirstOrDefaultAsync();
                if(roi >0 ) piRate = roi;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(ex.Message + " Something went wrong! An error occurred while fetching penal rate for recurring deposit");
            }
            return piRate;
        }

        public async Task<List<TermDeposit_Roi_Template>> GetTermDepositRateOfInterestList (string SchemeType, string brCode)
        {
            List<TermDeposit_Roi_Template> result = new();
            // Accept one type for existing callers or a comma-separated list for maintenance.
            var schemeTypes = SchemeType.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            try
            {
                var roiList = await (from roi in CSISContext.TermDeposit_Roi_Template
                                     join scheme in CSISContext.TermDeposit_Schemes on roi.TDScheme_Id equals scheme.TDScheme_Id
                                     where schemeTypes.Contains(scheme.TDSchemeType) && scheme.TDScheme_Delete == false
                                     && scheme.BrCode == brCode && roi.BrCode == brCode
                                     orderby roi.TDScheme_Id, roi.Wef, roi.PeriodType, roi.PeriodBegin
                                     select new TermDeposit_Roi_Template
                                     {
                                         Roi_Id = roi.Roi_Id,
                                         TDScheme_Id = roi.TDScheme_Id,
                                         TDHolderType = roi.TDHolderType,
                                         Wef = (DateTime)roi.Wef,
                                         PeriodType = roi.PeriodType,
                                         PeriodBegin = roi.PeriodBegin,
                                         PeriodEnd = roi.PeriodEnd,
                                         Roi = roi.Roi,
                                         PenalRateForRD = roi.PenalRateForRD,
                                         BrCode = roi.BrCode ,
                                         Usr_Id = roi.Usr_Id,
                                         Yr_Id = roi.Yr_Id,
                                         TDRoi_Delete = roi.TDRoi_Delete,
                                     }).ToListAsync();
                if (roiList != null && roiList.Count > 0) result = roiList;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(ex.Message + " Something went wrong! An error occurred while fetching Termdeposit rate of interst list");
            }
            return result;
        }

        public async Task<double> GetSecurityDepositRoi(long schemeId, DateTime toDate, string brCode)
        {
            var roi = await  CSISContext.TermDeposit_Roi_Template.Where(x => x.TDScheme_Id == schemeId && x.Wef <= toDate && x.BrCode == brCode)
                .OrderByDescending(x => x.Wef)
                .Select(x => x.Roi)
                .FirstOrDefaultAsync();
            return roi;
        }
    }
}
