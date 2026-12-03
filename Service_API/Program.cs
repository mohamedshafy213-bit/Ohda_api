using System.IdentityModel.Tokens.Jwt;
using Entities.Models.Databases;
using Microsoft.EntityFrameworkCore;
using Service_API.Extensions;
using Service_API.Helpers;
using Service_API.Middleware;

namespace Service_API;

public class Program
{
    public static async Task Main(string[] args)
    {
        Console.WriteLine("==================================================");
        Console.WriteLine("         OHDA INVENTORY SYSTEM - SERVICE API      ");
        Console.WriteLine("==================================================");

        try
        {
            var builder = WebApplication.CreateBuilder(args);

            // Clear default claim mapping so standard JWT claim names match ClaimTypes
            JwtSecurityTokenHandler.DefaultInboundClaimTypeMap.Clear();

            // Add services to the container
            builder.Services.AddControllers()
                .AddJsonOptions(options =>
                {
                    options.JsonSerializerOptions.NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString;
                    options.JsonSerializerOptions.Converters.Add(new NullableIntConverter());
                    options.JsonSerializerOptions.Converters.Add(new IntConverter());
                    options.JsonSerializerOptions.Converters.Add(new NullableDecimalConverter());
                    options.JsonSerializerOptions.Converters.Add(new DecimalConverter());
                    options.JsonSerializerOptions.Converters.Add(new NullableLongConverter());
                    options.JsonSerializerOptions.Converters.Add(new LongConverter());
                });

            builder.Services.AddMemoryCache();
            builder.Services.AddSingleton(TimeProvider.System);

            builder.Services.ConfigureSwaggerGen();
            builder.Services.ConfigureAutoMapper();
            builder.Services.ConfigureLogger(builder.Configuration);
            builder.Services.ConfigureHttpContext();
            builder.Services.ConfigureDataBase(builder.Configuration);
            builder.Services.ConfigureRepositoryWrapper();
            builder.Services.ConfigureJwtBearer(builder.Configuration);
            builder.Services.AddSingleton<Contracts.Interfaces.Services.ISystemClock, Service_API.Services.EgyptSystemClock>();
            builder.Services.AddScoped<Contracts.Interfaces.Services.IBranchClock, Service_API.Services.BranchClock>();
            builder.Services.AddScoped<Contracts.Interfaces.Services.IBranchOperationsService, Service_API.Services.BranchOperationsService>();
            builder.Services.AddScoped<Contracts.Interfaces.Services.IAuditTrailService, Service_API.Services.AuditTrailService>();
            builder.Services.AddSingleton<Contracts.Interfaces.Services.IManagerOverrideService, Service_API.Services.ManagerOverrideService>();
            builder.Services.AddSingleton<Service_API.Services.PdfRenderService>();
            builder.Services.AddScoped<Service_API.Services.ExpiryWriteOffService>();
            builder.Services.AddHostedService<Service_API.Services.ExpiryBackgroundWorker>();
            builder.Services.AddHttpClient();
            builder.Services.AddScoped<Service_API.Services.IWhatsAppService, Service_API.Services.WhatsAppService>();
            builder.Services.AddHostedService<Service_API.Services.BookingReminderBackgroundWorker>();
            builder.Services.AddScoped<Service_API.Services.IOutboxService, Service_API.Services.OutboxService>();

            builder.Services.AddResponseCompression(options =>
            {
                options.EnableForHttps = true;
            });

            builder.Services.AddCors(options =>
                options.AddDefaultPolicy(b => b.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod()));

            var app = builder.Build();

            // Output connection string info for debugging
            var provider = app.Configuration["DatabaseProvider"] ?? "SqlServer";
            var activeConnKey = provider switch
            {
                "Postgres" => "PostgresConnection",
                "Oracle" => "OracleConnection",
                _ => "SqlServerConnection"
            };
            var connStr = app.Configuration.GetConnectionString(activeConnKey);
            Console.WriteLine($"[Config] Provider: {provider}");
            Console.WriteLine($"[Config] Active Connection: {connStr}");

            // Apply EF Core migrations and initial seeding
            Console.WriteLine("[Database] Initializing database & running schema synchronizer...");
            using (var scope = app.Services.CreateScope())
            {
                var dbContext = scope.ServiceProvider.GetRequiredService<RepositoryContext>();
                
                // Step 1: Ensure all physical tables and columns exist in database
                try
                {
                    dbContext.Database.SetCommandTimeout(60);
                    await DatabaseSchemaSynchronizer.EnsureSchemaAsync(dbContext);
                }
                catch (Exception ex)
                {
                    Console.ForegroundColor = ConsoleColor.Yellow;
                    Console.WriteLine($"[Database Schema Warning]: {ex.Message}");
                    Console.ResetColor();
                }

                // Step 2: Apply EF Migrations
                try
                {
                    dbContext.Database.SetCommandTimeout(60);
                    await dbContext.Database.MigrateAsync();
                    Console.WriteLine("[Database] EF Migrations applied successfully.");
                }
                catch (Exception ex)
                {
                    Console.ForegroundColor = ConsoleColor.Yellow;
                    Console.WriteLine($"[Database Migration Warning]: {ex.Message}");
                    Console.ResetColor();
                }

                try
                {
                    var operations = scope.ServiceProvider.GetRequiredService<Contracts.Interfaces.Services.IBranchOperationsService>();
                    await operations.InitializeLegacyPeriodsAsync();
                }
                catch (Exception ex)
                {
                    Console.ForegroundColor = ConsoleColor.Yellow;
                    Console.WriteLine($"[Operational Period Initialization Warning]: {ex.Message}");
                    Console.ResetColor();
                }

                // Step 3: Run data seeders
                try
                {
                    await DatabaseSeeder.SeedAsync(dbContext, app.Configuration);
                    Console.WriteLine("[Database] Initial data seeding completed.");
                }
                catch (Exception ex)
                {
                    Console.ForegroundColor = ConsoleColor.Yellow;
                    Console.WriteLine($"[Database Seeder Warning]: {ex.Message}");
                    Console.ResetColor();
                }
            }

            app.UseSwagger();
            app.UseSwaggerUI(c =>
            {
                c.DocExpansion(Swashbuckle.AspNetCore.SwaggerUI.DocExpansion.None);
            });

            // Centralized performance and request timing middleware
            app.UseMiddleware<PerformanceMonitoringMiddleware>();
            app.UseMiddleware<ExceptionMiddleware>();
            app.UseResponseCompression();

            app.UseCors();
            app.UseStaticFiles();
            app.UseAuthentication();
            app.UseAuthorization();

            app.MapGet("/", context =>
            {
                context.Response.Redirect("/swagger");
                return Task.CompletedTask;
            }).AllowAnonymous();

            app.MapControllers();

            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine("--> Application configured successfully. Starting server...");
            Console.ResetColor();

            await app.RunAsync();
        }
        catch (Exception fatalEx)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine("==================================================");
            Console.WriteLine($"[FATAL CRASH ON STARTUP]: {fatalEx.Message}");
            Console.WriteLine(fatalEx.ToString());
            Console.WriteLine("==================================================");
            Console.ResetColor();
            throw;
        }
    }
}
