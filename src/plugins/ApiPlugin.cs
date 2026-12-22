using System;
using System.Collections.Generic;
using System.Linq;
using EasyWT.Rules;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;

namespace EasyWT.Plugins
{
    /// <summary>Who called the action, with roles read from Dataverse, never from the request.</summary>
    public sealed class Caller
    {
        /// <summary>Fixed ids of the security roles in the solution. solution/build.py uses the same list.</summary>
        public static readonly IReadOnlyDictionary<Guid, Role> RoleIds = new Dictionary<Guid, Role>
        {
            [new Guid("e3a10000-0000-4000-8000-000000000001")] = Role.TaxUser,
            [new Guid("e3a10000-0000-4000-8000-000000000002")] = Role.ArAp,
            [new Guid("e3a10000-0000-4000-8000-000000000003")] = Role.Approver1,
            [new Guid("e3a10000-0000-4000-8000-000000000004")] = Role.Approver2,
            [new Guid("e3a10000-0000-4000-8000-000000000005")] = Role.Approver3,
            [new Guid("e3a10000-0000-4000-8000-000000000006")] = Role.Admin,
            [new Guid("e3a10000-0000-4000-8000-000000000007")] = Role.SuperAdmin
        };
        public static readonly Guid ServiceRoleId = new Guid("e3a10000-0000-4000-8000-000000000008");

        public Guid UserId { get; }
        public Actor Actor { get; }
        /// <summary>The account the flows run under.</summary>
        public bool IsService { get; }

        public Caller(Store db, Guid userId)
        {
            UserId = userId;
            var roles = db.All("systemuserroles", new[] { "roleid" }, ("systemuserid", userId)).Select(r => r.GetAttributeValue<Guid>("roleid")).ToList();
            var teams = db.All("teammembership", new[] { "teamid" }, ("systemuserid", userId)).Select(t => t.GetAttributeValue<Guid>("teamid"));
            roles.AddRange(db.AllIn("teamroles", new[] { "roleid" }, "teamid", teams).Select(r => r.GetAttributeValue<Guid>("roleid")));
            // Roles are copied to each business unit; the copy points to the original.
            var ids = db.AllIn("role", new[] { "roleid", "parentrootroleid" }, "roleid", roles.Distinct())
                .Select(r => r.GetAttributeValue<EntityReference>("parentrootroleid")?.Id ?? r.Id).Distinct().ToList();
            IsService = ids.Contains(ServiceRoleId);
            Actor = new Actor(userId.ToString(), ids.Where(RoleIds.ContainsKey).Select(i => RoleIds[i]).ToArray());
        }

        public void RequireService() { if (!IsService) throw new RuleException("Only the EasyWT service account can do this."); }
        public void RequireMember() { if (Actor.Roles.Count == 0) throw new RuleException("You do not have an EasyWT role."); }
        public void RequireAny(params Role[] roles)
        { if (!Actor.Roles.Any(roles.Contains)) throw new RuleException("You do not have the role for this action."); }
    }

    public sealed class Call
    {
        private readonly IPluginExecutionContext context;
        public Store Db { get; }
        public Caller Caller { get; }
        public DateTime Now => context.OperationCreatedOn;
        public Call(IPluginExecutionContext c, Store db) { context = c; Db = db; Caller = new Caller(db, c.InitiatingUserId); }

        public string? Text(string name) => context.InputParameters.Contains(name) ? context.InputParameters[name] as string : null;
        public string Required(string name) => Text(name) is string s && s.Trim().Length > 0 ? s.Trim() : throw new RuleException($"{name} is required.");
        public Guid Id(string name) => Guid.TryParse(Required(name), out var g) ? g : throw new RuleException($"{name} is not a valid id.");
        public Guid? OptionalId(string name) => string.IsNullOrWhiteSpace(Text(name)) ? (Guid?)null : Id(name);
        public int Number(string name) => context.InputParameters.Contains(name) && context.InputParameters[name] is int i ? i : throw new RuleException($"{name} is required.");
        public bool Flag(string name) => context.InputParameters.Contains(name) && context.InputParameters[name] is bool b && b;
        public void Return(string name, object value) => context.OutputParameters[name] = value;
    }

    /// <summary>Base of every Custom API. Runs inside the Dataverse transaction, so an error undoes everything.</summary>
    public abstract class ApiPlugin : IPlugin
    {
        public void Execute(IServiceProvider provider)
        {
            var context = (IPluginExecutionContext)provider.GetService(typeof(IPluginExecutionContext));
            // System rights: users only have read access, and Caller checks their role.
            var service = ((IOrganizationServiceFactory)provider.GetService(typeof(IOrganizationServiceFactory))).CreateOrganizationService(null);
            try { Run(new Call(context, new Store(service))); }
            catch (RuleException e) { throw new InvalidPluginExecutionException(e.Message); }
        }
        protected abstract void Run(Call call);
    }
}
