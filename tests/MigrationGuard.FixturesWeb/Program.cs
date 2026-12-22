using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.Services.AddDbContext<MigrationGuard.FixturesWeb.WebContext>(options => options.UseNpgsql("Host=unused"));
builder.Services.AddControllers();
builder.Build().Run();

namespace MigrationGuard.FixturesWeb
{
    public class WebContext(DbContextOptions<WebContext> options) : DbContext(options);

    /// <summary>One type like this is enough to make the whole assembly unreadable without ASP.NET Core.</summary>
    public class OrdersController : ControllerBase;
}
