using BrewIoT.Server.Data.Contexts;
using BrewIoT.Shared.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BrewIoT.Server.ApiService.Controllers;

[Route("[controller]")]
[ApiController]
public class RecipeController(BrewContext context) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IEnumerable<Recipe>>> Get(CancellationToken cancellationToken) =>
        Ok(await context.Recipes.Select(LegacyProjections.Recipe).ToListAsync(cancellationToken));

    [HttpPost]
    public async Task<ActionResult<Recipe>> Post([FromBody] Recipe recipe, CancellationToken cancellationToken)
    {
        var row = new Data.Models.Recipe { Name = recipe.Name, Version = recipe.Version };
        context.Recipes.Add(row);
        await context.SaveChangesAsync(cancellationToken);
        return Ok(new Recipe { Id = row.Id, Name = row.Name, Version = row.Version });
    }
}
