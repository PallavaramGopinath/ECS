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
            // Menu rows are a shared catalogue. Gate only the new ECS setup link without
            // changing the historical branch visibility of existing PCARDB menu items.
            const string setupRoute = "ecs-sharecapital-loan-selection";
            bool IsSetup(MenuForm form) => string.Equals(form.FormName?.Trim(), setupRoute, StringComparison.OrdinalIgnoreCase);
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
