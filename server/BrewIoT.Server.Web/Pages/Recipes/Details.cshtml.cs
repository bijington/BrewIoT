using BrewIoT.Shared.Models;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace BrewIoT.Server.Web.Pages.Recipes
{
    public class DetailsModel : PageModel
    {
        public Recipe Recipe { get; set; } = default!;
    }
}
