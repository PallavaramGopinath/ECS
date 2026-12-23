using Infin8.Coapp.Dto;
using Infin8.Coapp.Repository;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.BusinessLogic
{
    public class MenuMainHandler : IMenuMainHandler
    {
        readonly IUnitOfWork _unitOfWork;
        public MenuMainHandler(IUnitOfWork unitOfWork)
        {
            _unitOfWork = unitOfWork;
        }

        public async Task<List<MenuMain>> GetMenuStructureAsync(string brCode, string role)
        {
            var menus = await _unitOfWork.MenuMain.GetMenuStructureAsync(brCode, role);
            // Menu rows are a shared catalogue. Gate only the ECS setup links without
            // changing the historical branch visibility of existing PCARDB menu items.
            string[] setupRoutes = ["ecs-sharecapital-loan-selection", "ecs-loan-sanction-deductions"];
            bool IsSetup(MenuForm form) => setupRoutes.Contains(form.FormName?.Trim(), StringComparer.OrdinalIgnoreCase);
            if (menus.SelectMany(m => m.SubMenus).SelectMany(s => s.Forms).Any(IsSetup)
                && !await _unitOfWork.EcsShareCapitalSetup.IsEcsAsync(brCode))
            {
                foreach (var sub in menus.SelectMany(m => m.SubMenus))
                    sub.Forms.RemoveAll(f => IsSetup(f));
            }
            return menus;
        }
    }
}
