using EasyWT.Plugins;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Query;
namespace EasyWT.Plugins.Tests;

/// <summary>Just enough Dataverse: rows, equality and "in" filters, 5000-row pages and rollback on error.</summary>
sealed class FakeDataverse : IOrganizationService, IOrganizationServiceFactory, IServiceProvider
{
    Dictionary<(string, Guid), Entity> rows = new();
    PluginContext context = null!;
    public DateTime Now = new(2026, 5, 5, 3, 0, 0, DateTimeKind.Utc);
    public int PageSize = 5000;

    static Entity Copy(Entity e) { var c = new Entity(e.LogicalName, e.Id); foreach (var a in e.Attributes) c[a.Key] = a.Value; return c; }
    public IEnumerable<Entity> Rows(string table) => rows.Values.Where(e => e.LogicalName == table).Select(Copy);
    public Entity Row(string table, string id) => Copy(rows[(table, Guid.Parse(id))]);

    public Guid Create(Entity e)
    {
        var c = Copy(e); if (c.Id == Guid.Empty) c.Id = Guid.NewGuid();
        c[c.LogicalName + "id"] = c.Id; rows[(c.LogicalName, c.Id)] = c; return c.Id;
    }
    public void Update(Entity e)
    {
        if (!rows.TryGetValue((e.LogicalName, e.Id), out var old)) throw new InvalidOperationException($"{e.LogicalName} not found");
        var c = Copy(old); foreach (var a in e.Attributes) c[a.Key] = a.Value; rows[(c.LogicalName, c.Id)] = c;
    }
    public void Delete(string t, Guid id) { if (!rows.Remove((t, id))) throw new InvalidOperationException("not found"); }
    public Entity Retrieve(string t, Guid id, ColumnSet c) => Copy(rows[(t, id)]);
    static object? Plain(object? v) => v switch { EntityReference r => r.Id, OptionSetValue o => o.Value, _ => v };
    public EntityCollection RetrieveMultiple(QueryBase query)
    {
        var q = (QueryExpression)query;
        var all = rows.Values.Where(e => e.LogicalName == q.EntityName && q.Criteria.Conditions.All(c =>
        {
            var v = Plain(e.Contains(c.AttributeName) ? e[c.AttributeName] : null);
            bool Eq(object x) => v is string s && x is string t ? string.Equals(s, t, StringComparison.OrdinalIgnoreCase) : Equals(v, x);
            return c.Operator switch { ConditionOperator.Equal => Eq(c.Values[0]), ConditionOperator.In => c.Values.Any(Eq), ConditionOperator.GreaterEqual => v is IComparable a && a.CompareTo(c.Values[0]) >= 0, ConditionOperator.LessThan => v is IComparable b && b.CompareTo(c.Values[0]) < 0, _ => throw new NotSupportedException() };
        })).OrderBy(e => e.Id).ToList();
        var page = all.Skip((q.PageInfo.PageNumber - 1) * PageSize).Take(PageSize).Select(e =>
        {   // Unrequested columns are missing, as in Dataverse.
            var c = new Entity(e.LogicalName, e.Id); foreach (var a in e.Attributes) if (q.ColumnSet.AllColumns || q.ColumnSet.Columns.Contains(a.Key)) c[a.Key] = a.Value; return c;
        }).ToList();
        return new EntityCollection(page) { MoreRecords = q.PageInfo.PageNumber * PageSize < all.Count };
    }
    public OrganizationResponse Execute(OrganizationRequest r) { foreach (var e in ((CreateMultipleRequest)r).Targets.Entities) Create(e); return new(); }
    public void Associate(string a, Guid b, Relationship c, EntityReferenceCollection d) => throw new NotSupportedException();
    public void Disassociate(string a, Guid b, Relationship c, EntityReferenceCollection d) => throw new NotSupportedException();

    public IOrganizationService CreateOrganizationService(Guid? userId) => userId == null ? this : throw new InvalidOperationException("expected system rights");
    public object GetService(Type t) => t == typeof(IPluginExecutionContext) ? context : this;

    public ParameterCollection Call<T>(Guid user, params (string, object)[] input) where T : ApiPlugin, new()
    {
        context = new() { InitiatingUserId = user, OperationCreatedOn = Now };
        foreach (var (k, v) in input) context.InputParameters[k] = v;
        var before = new Dictionary<(string, Guid), Entity>(rows);
        try { new T().Execute(this); return context.OutputParameters; }
        catch { rows = before; throw; }
    }
    public string Fails<T>(Guid user, params (string, object)[] input) where T : ApiPlugin, new() =>
        Assert.Throws<InvalidPluginExecutionException>(() => Call<T>(user, input)).Message;
}

sealed class PluginContext : IPluginExecutionContext
{
    public ParameterCollection InputParameters { get; } = new(); public ParameterCollection OutputParameters { get; } = new(); public ParameterCollection SharedVariables { get; } = new();
    public Guid InitiatingUserId { get; set; } public DateTime OperationCreatedOn { get; set; } public Guid UserId => InitiatingUserId;
    public int Stage => 30; public IPluginExecutionContext ParentContext => null!; public int Mode => 0; public int IsolationMode => 2; public int Depth => 1;
    public string MessageName => ""; public string PrimaryEntityName => "none"; public Guid? RequestId => null; public string SecondaryEntityName => "none";
    public Guid BusinessUnitId => default; public Guid OrganizationId => default; public string OrganizationName => ""; public Guid PrimaryEntityId => default;
    public EntityImageCollection PreEntityImages { get; } = new(); public EntityImageCollection PostEntityImages { get; } = new(); public EntityReference OwningExtension => null!;
    public Guid CorrelationId => default; public bool IsExecutingOffline => false; public bool IsOfflinePlayback => false; public bool IsInTransaction => true; public Guid OperationId => default;
}
