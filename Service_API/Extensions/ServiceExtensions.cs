using Contracts.interfaces.Repository;
using Entities.Models.Databases;
using Entities.Models.Databases.OracleDb;
using Entities.Models.Databases.PostgresDb;
using Entities.Models.Databases.SqlDb;
using Entities.Models.Interfaces;
using Entities.Models.Services;
using LoggerService;
using Mapster;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Repositories.Repositories;
using Service_API.Helpers;
using System.Security.Claims;
using System.Text;

namespace Service_API.Extensions;

public static class ServiceExtensions
{
    public static void ConfigureAutoMapper(this IServiceCollection services)
    {
        TypeAdapterConfig<Contracts.DTOs.User.UserCreateDto, Entities.Models.Tables.User>
            .NewConfig()
            .Map(dest => dest.PasswordHash, src => src.Password);

        TypeAdapterConfig<Entities.Models.Tables.User, Contracts.DTOs.User.UserDto>
            .NewConfig()
            .Map(dest => dest.UserGroupName, src => src.UserGroup != null ? src.UserGroup.Name : null);

        TypeAdapterConfig<Entities.Models.Tables.ApprovalConfig, Contracts.DTOs.ApprovalConfig.ApprovalConfigDto>
            .NewConfig()
            .Map(dest => dest.UserGroupName, src => src.UserGroup != null ? src.UserGroup.Name : null);

        TypeAdapterConfig<Entities.Models.Tables.ProductExitRequest, Contracts.DTOs.ProductExitRequest.ProductExitRequestDto>
            .NewConfig()
            .Map(dest => dest.DepartmentName, src => src.Department != null ? src.Department.Name : null)
            .Map(dest => dest.RequestedByUsername, src => src.RequestedByUser != null ? src.RequestedByUser.Username : null)
            .Map(dest => dest.RequestedByPersonName, src => src.RequestedByUser != null ? (src.RequestedByUser.PersonName ?? src.RequestedByUser.Username) : null)
            .Map(dest => dest.SupervisorUsername, src => src.Supervisor != null ? src.Supervisor.Username : null)
            .Map(dest => dest.SupervisorPersonName, src => src.Supervisor != null ? (src.Supervisor.PersonName ?? src.Supervisor.Username) : null)
            .Map(dest => dest.ManagerUsername, src => src.Manager != null ? src.Manager.Username : null)
            .Map(dest => dest.ManagerPersonName, src => src.Manager != null ? (src.Manager.PersonName ?? src.Manager.Username) : null);

        TypeAdapterConfig<Entities.Models.Tables.ProductExitRequestItem, Contracts.DTOs.ProductExitRequest.ProductExitRequestItemDto>
            .NewConfig()
            .Map(dest => dest.ProductName, src => src.Product != null ? src.Product.Name : null)
            .Map(dest => dest.ProductSKU, src => src.Product != null ? src.Product.SKU : null);

        TypeAdapterConfig<Entities.Models.Tables.ProductEntryRequest, Contracts.DTOs.ProductEntryRequest.ProductEntryRequestDto>
            .NewConfig()
            .Map(dest => dest.DepartmentName, src => src.Department != null ? src.Department.Name : null)
            .Map(dest => dest.ReceivedByUsername, src => src.ReceivedByUser != null ? src.ReceivedByUser.Username : null)
            .Map(dest => dest.ReceivedByPersonName, src => src.ReceivedByUser != null ? (src.ReceivedByUser.PersonName ?? src.ReceivedByUser.Username) : null)
            .Map(dest => dest.SupervisorUsername, src => src.Supervisor != null ? src.Supervisor.Username : null)
            .Map(dest => dest.SupervisorPersonName, src => src.Supervisor != null ? (src.Supervisor.PersonName ?? src.Supervisor.Username) : null)
            .Map(dest => dest.ManagerUsername, src => src.Manager != null ? src.Manager.Username : null)
            .Map(dest => dest.ManagerPersonName, src => src.Manager != null ? (src.Manager.PersonName ?? src.Manager.Username) : null);

        TypeAdapterConfig<Entities.Models.Tables.ProductEntryRequestItem, Contracts.DTOs.ProductEntryRequest.ProductEntryRequestItemDto>
            .NewConfig()
            .Map(dest => dest.ProductName, src => src.Product != null ? src.Product.Name : null)
            .Map(dest => dest.ProductSKU, src => src.Product != null ? src.Product.SKU : null);

        services.AddMapster();
    }

    public static void ConfigureLogger(this IServiceCollection services, IConfiguration Configuration)
    {
        switch (Configuration["DatabaseProvider"])
        {
            case "Oracle":
                services.AddSingleton<ILoggerManager>(logger => new LoggerManager(Configuration["DatabaseProvider"],
                    Configuration.GetConnectionString("OracleConnection")));
                break;
            case "Postgres":
                services.AddSingleton<ILoggerManager>(logger => new LoggerManager(Configuration["DatabaseProvider"],
                    Configuration.GetConnectionString("PostgresConnection")));
                break;
            case "SqlServer":
            default:
                services.AddSingleton<ILoggerManager>(logger => new LoggerManager(Configuration["DatabaseProvider"] ?? "SqlServer",
                    Configuration.GetConnectionString("SqlServerConnection")));
                break;
        }
    }

    public static void ConfigureHttpContext(this IServiceCollection services)
    {
        services.AddSingleton<IHttpContextAccessor, HttpContextAccessor>();
    }

    public static void ConfigureDataBase(this IServiceCollection services, IConfiguration Configuration)
    {
        switch (Configuration["DatabaseProvider"])
        {
            case "Oracle":
                throw new NotSupportedException("Oracle provider is not enabled in this deployment.");
            case "Postgres":
                AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
                services.AddDbContext<RepositoryContext, PostgresContext>((serviceProvider, options) =>
                {
                    options.UseNpgsql(Configuration.GetConnectionString("PostgresConnection"), b => 
                    {
                        b.MigrationsAssembly("Entities");
                        b.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery);
                    })
                    .UseSnakeCaseNamingConvention();
                });
                break;
            case "SqlServer":
            default:
                services.AddSingleton<Service_API.Middleware.QueryCounterInterceptor>();
                services.AddDbContext<RepositoryContext, SqlServerContext>((serviceProvider, options) =>
                {
                    var interceptor = serviceProvider.GetRequiredService<Service_API.Middleware.QueryCounterInterceptor>();
                    options.AddInterceptors(interceptor);
                    options.UseSqlServer(Configuration.GetConnectionString("SqlServerConnection"), b =>
                    {
                        b.MigrationsAssembly("Entities");
                        b.EnableRetryOnFailure(maxRetryCount: 3, maxRetryDelay: TimeSpan.FromSeconds(3), errorNumbersToAdd: null);
                        b.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery);
                    });
                });
                break;
        }
    }

    public static void ConfigureRepositoryWrapper(this IServiceCollection services)
    {
        services.AddScoped<CurrentBranchService>();
        services.AddScoped<ICurrentTenant>(sp => sp.GetRequiredService<CurrentBranchService>());
        services.AddScoped<ICurrentBranch>(sp => sp.GetRequiredService<CurrentBranchService>());
        services.AddScoped<ITenantService>(sp => sp.GetRequiredService<CurrentBranchService>());
        services.AddScoped<IRepositoryWrapper, RepositoryWrapper>();
        services.AddScoped<IJwtTokenGenerator, JwtTokenGenerator>();
        services.AddScoped<Contracts.Interfaces.Services.IInventoryAllocationService, Service_API.Services.InventoryAllocationService>();

        // Background worker channel & hosted service
        services.AddSingleton<Service_API.Services.IBackgroundTaskQueue, Service_API.Services.BackgroundTaskQueue>();
        services.AddHostedService<Service_API.Services.QueuedHostedService>();
    }

    public static void ConfigureJwtBearer(this IServiceCollection services, IConfiguration configuration)
    {
        var jwtSettings = configuration.GetSection("JwtSettings");
        var secretKey = jwtSettings["SecretKey"] ?? "SuperSecretKeyForOhdaInventoryApiSystem2026!";
        var issuer = jwtSettings["Issuer"] ?? "OhdaInventoryApi";
        var audience = jwtSettings["Audience"] ?? "OhdaInventoryUsers";

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secretKey));

        services.AddAuthentication(options =>
        {
            options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
            options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
        })
        .AddJwtBearer(options =>
        {
            options.RequireHttpsMetadata = false;
            options.SaveToken = true;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidateLifetime = true,
                ValidateIssuerSigningKey = true,
                ValidIssuer = issuer,
                ValidAudience = audience,
                IssuerSigningKey = key,
                RoleClaimType = ClaimTypes.Role,
                NameClaimType = ClaimTypes.NameIdentifier,
                ClockSkew = TimeSpan.Zero
            };
            options.Events = new JwtBearerEvents
            {
                OnTokenValidated = context =>
                {
                    if (context.Principal?.Identity is ClaimsIdentity identity)
                    {
                        var roleClaim = identity.FindFirst(ClaimTypes.Role) ?? identity.FindFirst("role") ?? identity.FindFirst("Role");
                        if (roleClaim != null)
                        {
                            if (!identity.HasClaim(c => c.Type == ClaimTypes.Role && c.Value == roleClaim.Value))
                            {
                                identity.AddClaim(new Claim(ClaimTypes.Role, roleClaim.Value));
                            }
                            if (!identity.HasClaim(c => c.Type == "role" && c.Value == roleClaim.Value))
                            {
                                identity.AddClaim(new Claim("role", roleClaim.Value));
                            }
                        }

                        var idClaim = identity.FindFirst(ClaimTypes.NameIdentifier) 
                                   ?? identity.FindFirst("nameid") 
                                   ?? identity.FindFirst("sub") 
                                   ?? identity.FindFirst("user_id") 
                                   ?? identity.FindFirst("id");
                        if (idClaim != null)
                        {
                            if (!identity.HasClaim(c => c.Type == ClaimTypes.NameIdentifier && c.Value == idClaim.Value))
                            {
                                identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, idClaim.Value));
                            }
                            if (!identity.HasClaim(c => c.Type == "sub" && c.Value == idClaim.Value))
                            {
                                identity.AddClaim(new Claim("sub", idClaim.Value));
                            }
                            if (!identity.HasClaim(c => c.Type == "nameid" && c.Value == idClaim.Value))
                            {
                                identity.AddClaim(new Claim("nameid", idClaim.Value));
                            }
                        }
                    }
                    return Task.CompletedTask;
                }
            };
        });

        services.AddAuthorization(options =>
        {
            options.DefaultPolicy = new AuthorizationPolicyBuilder()
                .AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser()
                .Build();
        });
    }

    public static void ConfigureSwaggerGen(this IServiceCollection services)
    {
        services.AddEndpointsApiExplorer();

        services.AddSwaggerGen(options =>
        {
            options.CustomSchemaIds(type => type.FullName);
            options.ResolveConflictingActions(apiDescriptions => apiDescriptions.First());

            options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
            {
                Name = "Authorization",
                In = ParameterLocation.Header,
                Description = "Enter JWT Bearer token: 'Bearer YOUR_TOKEN'",
                Type = SecuritySchemeType.ApiKey,
                BearerFormat = "JWT",
                Scheme = "Bearer"
            });

            options.AddSecurityRequirement(new OpenApiSecurityRequirement
            {
                {
                    new OpenApiSecurityScheme
                    {
                        Reference = new OpenApiReference
                        {
                            Type = ReferenceType.SecurityScheme,
                            Id = "Bearer"
                        }
                    },
                    Array.Empty<string>()
                }
            });
        });
    }
}
