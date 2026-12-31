using Microsoft.EntityFrameworkCore;

namespace BrewIoT.Server.Data.Contexts;

public partial class BrewContext(DbContextOptions options) : DbContext(options);
