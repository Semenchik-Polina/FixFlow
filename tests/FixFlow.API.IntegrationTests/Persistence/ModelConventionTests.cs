using System.Text.RegularExpressions;
using FixFlow.API.IntegrationTests.Fixtures;
using FixFlow.API.IntegrationTests.Persistence.TestModel;
using FixFlow.Application.Auth;
using FixFlow.Application.Identity;
using FixFlow.Application.Persistence;
using FixFlow.Domain;
using FixFlow.Domain.Organizations;
using FixFlow.Infrastructure.Persistence;
using FixFlow.Infrastructure.Persistence.Events;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using NodaTime.Testing;

namespace FixFlow.API.IntegrationTests.Persistence;

/// <summary>
/// Guards every entity, present and future: run against the app's model (real entities from T1.2 on) and the test
/// model (which has an entity for every convention, so the checks are never vacuous).
/// </summary>
public partial class ModelConventionTests(FixFlowApiFactory api)
{
    public static TheoryData<string> Models => [nameof(FixFlowDbContext), nameof(TestDbContext)];

    [Fact]
    public async Task TestModel_HasAnEntityForEveryConvention()
    {
        var entityTypes = (await ModelAsync(nameof(TestDbContext))).GetEntityTypes().ToList();

        Assert.Contains(entityTypes, t => typeof(IOrganizationOwned).IsAssignableFrom(t.ClrType));
        Assert.Contains(entityTypes, t => typeof(ISoftDeletable).IsAssignableFrom(t.ClrType));
        Assert.Contains(entityTypes, t => typeof(IHasRowVersion).IsAssignableFrom(t.ClrType));
        Assert.Contains(entityTypes, t => t.GetProperties().Any(p => p.ClrType == typeof(Instant)));
        Assert.Contains(entityTypes, t => t.GetProperties().Any(p => p.ClrType.IsEnum));
        Assert.Contains(entityTypes, t => t.GetIndexes().Any());
    }

    /// <summary>
    /// Isolation is the default (CLAUDE.md §3.1): an entity is organization-owned unless it is global by design and
    /// listed here with its reason. An owned entity is read only through its owner, so the owner decides.
    /// </summary>
    [Fact]
    public async Task Entities_AreOrganizationOwnedOrGlobal()
    {
        Type[] global =
        [
            // The boundary itself, found by slug before any organization context exists
            typeof(Organization),
            // A person's one account (D4); handlers reach other users through scoped queries only (plan P22)
            typeof(User),
            typeof(IdentityUserClaim<Guid>),
            typeof(IdentityUserLogin<Guid>),
            typeof(IdentityUserToken<Guid>),
        ];

        var violations = (await ModelAsync(nameof(FixFlowDbContext)))
            .GetEntityTypes()
            .Select(RootOwner)
            // The parent supplies the organization; RoleRows_AreScopedThroughTheirParent checks it.
            .Where(t => t.GetTableName() is not ("membership_roles" or "invite_roles"))
            .Where(t => !typeof(IOrganizationOwned).IsAssignableFrom(t.ClrType) && !global.Contains(t.ClrType))
            .Select(t => t.DisplayName())
            .Distinct();

        Assert.Empty(violations);
    }

    /// <summary>
    /// Handlers query what <see cref="IFixFlowDbContext"/> offers (plan P13), so it offers only organization-owned
    /// sets, the global ones listed here, and the scoped queries listed here (plan P22). A query that isn't a set can
    /// scope itself any way it likes, even turn the organization filter off, so its element type proves nothing: each
    /// one is listed by name, with its reason. A method returning a query would get past that list, so there are none.
    /// </summary>
    [Fact]
    public void DbContextInterface_ExposesOnlyScopedSets()
    {
        Type[] globalSets = [typeof(Organization)];
        string[] scopedQueries =
        [
            // The request's organization, including the roles projected by Infrastructure
            nameof(IFixFlowDbContext.OrganizationMemberships),
            nameof(IFixFlowDbContext.Invites),
            // The caller's own row
            nameof(IFixFlowDbContext.OwnAccount),
            // The caller's own memberships in every organization, read before any organization context exists
            nameof(IFixFlowDbContext.OwnMemberships),
        ];

        var queryables = typeof(IFixFlowDbContext)
            .GetProperties()
            .Where(p => QueryableElementType(p.PropertyType) is not null)
            .ToList();
        var sets = queryables.Where(p => IsDbSet(p.PropertyType)).ToList();
        var setElementTypes = sets.Select(p => QueryableElementType(p.PropertyType)!).ToList();

        Assert.NotEmpty(sets);
        Assert.DoesNotContain(
            setElementTypes, t => !typeof(IOrganizationOwned).IsAssignableFrom(t) && !globalSets.Contains(t));
        Assert.DoesNotContain(queryables.Except(sets), p => !scopedQueries.Contains(p.Name));
        Assert.DoesNotContain(
            typeof(IFixFlowDbContext).GetMethods(),
            m => !m.IsSpecialName && QueryableElementType(m.ReturnType) is not null);
    }

    [Theory]
    [MemberData(nameof(Models))]
    public async Task OrganizationOwnedEntities_HaveOrganizationFilterAndRequiredColumn(string model)
    {
        var violations = (await ModelAsync(model))
            .GetEntityTypes()
            .Where(t => typeof(IOrganizationOwned).IsAssignableFrom(t.ClrType))
            .Where(t =>
            {
                var organizationId = t.FindProperty(nameof(IOrganizationOwned.OrganizationId));
                return t.GetRootType().FindDeclaredQueryFilter(QueryFilters.Organization) is null
                    || organizationId is null
                    || organizationId.IsNullable
                    || organizationId.GetColumnName() != "organization_id";
            })
            .Select(t => t.DisplayName());

        Assert.Empty(violations);
    }

    [Theory]
    [MemberData(nameof(Models))]
    public async Task SoftDeletableEntities_HaveSoftDeleteFilter(string model)
    {
        var violations = (await ModelAsync(model))
            .GetEntityTypes()
            .Where(t => typeof(ISoftDeletable).IsAssignableFrom(t.ClrType))
            .Where(t => t.GetRootType().FindDeclaredQueryFilter(QueryFilters.SoftDelete) is null)
            .Select(t => t.DisplayName());

        Assert.Empty(violations);
    }

    [Theory]
    [MemberData(nameof(Models))]
    public async Task DatabaseNames_AreSnakeCase(string model)
    {
        var names = (await ModelAsync(model))
            .GetRelationalModel()
            .Tables
            .SelectMany(table => new[] { table.Name, table.PrimaryKey?.Name }
                .Concat(table.Columns.Select(c => c.Name))
                .Concat(table.ForeignKeyConstraints.Select(fk => fk.Name))
                .Concat(table.Indexes.Select(i => i.Name))
                .Concat(table.UniqueConstraints.Select(u => u.Name)))
            .OfType<string>();

        Assert.DoesNotContain(names, name => !SnakeCase().IsMatch(name));
    }

    /// <summary>
    /// The snake_case convention fixes a foreign key's name when the key is added, and doesn't follow a later rename of
    /// the principal's table (an Identity table renamed by its configuration, say). The name must match both tables.
    /// </summary>
    [Theory]
    [MemberData(nameof(Models))]
    public async Task ForeignKeyNames_NameTheirTables(string model)
    {
        var violations = (await ModelAsync(model))
            .GetRelationalModel()
            .Tables
            .SelectMany(table => table.ForeignKeyConstraints)
            .Where(fk => !fk.Name.StartsWith($"fk_{fk.Table.Name}_{fk.PrincipalTable.Name}_", StringComparison.Ordinal))
            .Select(fk => fk.Name);

        Assert.Empty(violations);
    }

    [Theory]
    [MemberData(nameof(Models))]
    public async Task Tables_AreInModuleSchemas(string model)
    {
        var violations = (await ModelAsync(model))
            .GetRelationalModel()
            .Tables
            .Where(table => string.IsNullOrEmpty(table.Schema) || table.Schema == "public")
            .Select(table => table.Name);

        Assert.Empty(violations);
    }

    [Theory]
    [MemberData(nameof(Models))]
    public async Task Instants_MapToTimestamptz(string model)
    {
        var violations = (await ModelAsync(model))
            .GetEntityTypes()
            .SelectMany(t => t.GetProperties())
            .Where(p => p.ClrType == typeof(Instant) || p.ClrType == typeof(Instant?))
            .Where(p => p.GetRelationalTypeMapping().StoreType != "timestamp with time zone")
            .Select(p => $"{p.DeclaringType.DisplayName()}.{p.Name}");

        Assert.Empty(violations);
    }

    [Theory]
    [MemberData(nameof(Models))]
    public async Task Enums_MapToText(string model)
    {
        var violations = (await ModelAsync(model))
            .GetEntityTypes()
            .SelectMany(t => t.GetProperties())
            .Where(p => (Nullable.GetUnderlyingType(p.ClrType) ?? p.ClrType).IsEnum)
            .Where(p => p.GetRelationalTypeMapping().StoreType != "text")
            .Select(p => $"{p.DeclaringType.DisplayName()}.{p.Name}");

        Assert.Empty(violations);
    }

    [Theory]
    [MemberData(nameof(Models))]
    public async Task RowVersions_MapToXmin(string model)
    {
        var violations = (await ModelAsync(model))
            .GetEntityTypes()
            .Where(t => typeof(IHasRowVersion).IsAssignableFrom(t.ClrType))
            .Select(t => t.FindProperty(nameof(IHasRowVersion.RowVersion))!)
            .Where(p => !p.IsConcurrencyToken
                || p.ValueGenerated != ValueGenerated.OnAddOrUpdate
                || p.GetColumnName() != "xmin"
                || p.GetRelationalTypeMapping().StoreType != "xid")
            .Select(p => p.DeclaringType.DisplayName());

        Assert.Empty(violations);
    }

    [Theory]
    [MemberData(nameof(Models))]
    public async Task EntityIds_AreNotGeneratedByTheDatabase(string model)
    {
        var violations = (await ModelAsync(model))
            .GetEntityTypes()
            .Where(t => typeof(Entity).IsAssignableFrom(t.ClrType) && t.BaseType is null)
            .Where(t => t.FindPrimaryKey()?.Properties is not [{ Name: nameof(Entity.Id), ValueGenerated: ValueGenerated.Never }])
            .Select(t => t.DisplayName());

        Assert.Empty(violations);
    }

    [Theory]
    [InlineData("membership_roles", typeof(OrganizationMembership))]
    [InlineData("invite_roles", typeof(Invite))]
    public async Task RoleRows_AreScopedThroughTheirParent(string table, Type parentType)
    {
        var model = await ModelAsync(nameof(FixFlowDbContext));
        var roles = Assert.Single(model.GetEntityTypes(), type => type.GetTableName() == table);

        Assert.NotNull(roles.FindDeclaredQueryFilter(QueryFilters.Organization));
        Assert.Equal(parentType, Assert.Single(roles.GetForeignKeys()).PrincipalEntityType.ClrType);
    }

    [Fact]
    public async Task Invite_UsesStatusAndHashForConcurrency()
    {
        var model = await ModelAsync(nameof(FixFlowDbContext));
        var invite = model.FindEntityType(typeof(Invite))!;

        Assert.True(invite.FindProperty(nameof(Invite.Status))!.IsConcurrencyToken);
        Assert.True(invite.FindProperty(nameof(Invite.TokenHash))!.IsConcurrencyToken);
    }

    [Fact]
    public async Task UserIds_AreNotGeneratedByTheDatabase()
    {
        // Not an Entity, so the convention above doesn't reach it: its configuration does
        var user = (await ModelAsync(nameof(FixFlowDbContext))).FindEntityType(typeof(User))!;

        Assert.Equal(ValueGenerated.Never, Assert.Single(user.FindPrimaryKey()!.Properties).ValueGenerated);
    }

    [Fact]
    public async Task Conventions_ManyToManyWithoutJoinClass_ModelBuilds()
    {
        await using var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<IClock>(new FakeClock(FixFlowApiFactory.SharedNow))
            .AddScoped<ICurrentUser>(_ => TestCurrentUser.WithoutOrganization())
            .AddFixFlowPersistence<ManyToManyDbContext>(_ => "Host=unused")
            .BuildServiceProvider();
        await using var scope = services.CreateAsyncScope();

        // Building the model needs no database
        var model = scope.ServiceProvider.GetRequiredService<ManyToManyDbContext>().Model;

        Assert.Contains(model.GetEntityTypes(), t => t.HasSharedClrType);
    }

    /// <summary>The design-time model: it keeps every annotation, unlike the runtime one.</summary>
    private async Task<IModel> ModelAsync(string model)
    {
        if (model == nameof(TestDbContext))
        {
            await using var scope = api.Persistence.CreateScope(TestCurrentUser.WithoutOrganization());
            return scope.Db.GetService<IDesignTimeModel>().Model;
        }

        await using var appScope = api.Services.CreateAsyncScope();
        return appScope.ServiceProvider.GetRequiredService<FixFlowDbContext>().GetService<IDesignTimeModel>().Model;
    }

    private static IReadOnlyEntityType RootOwner(IReadOnlyEntityType entityType) =>
        entityType.FindOwnership() is { } ownership ? RootOwner(ownership.PrincipalEntityType) : entityType;

    /// <summary>The <c>T</c> of a type that is or implements <see cref="IQueryable{T}"/>; null for any other type.</summary>
    private static Type? QueryableElementType(Type type) => type
        .GetInterfaces()
        .Append(type)
        .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IQueryable<>))
        ?.GetGenericArguments()[0];

    private static bool IsDbSet(Type type) => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(DbSet<>);

    [GeneratedRegex("^[a-z][a-z0-9_]*$")]
    private static partial Regex SnakeCase();

    /// <summary>A many-to-many with no join class: EF Core joins through a shared-type (dictionary) entity.</summary>
    private sealed class ManyToManyDbContext(
        DbContextOptions<ManyToManyDbContext> options, ICurrentUser currentUser, DomainEventDispatcher domainEvents)
        : FixFlowDbContext(options, currentUser, domainEvents)
    {
        protected override void OnModelCreating(ModelBuilder builder)
        {
            builder.Entity<Part>().HasMany(part => part.Widgets).WithMany();

            base.OnModelCreating(builder);
        }
    }

    private sealed class Part : Entity
    {
        public List<Widget> Widgets { get; } = [];
    }
}
