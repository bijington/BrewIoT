using BrewIoT.Shared.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace BrewIoT.Server.Web.Pages.Recipes
{
    public class EditModel : PageModel
    {
        [BindProperty]
        public Recipe Recipe { get; set; } = default!;
    }
}
