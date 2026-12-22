using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Query;

namespace EasyWT.Plugins
{
    /// <summary>Small helpers over the Dataverse service.</summary>
    public sealed class Store
    {
        private const int Batch = 500;
        private readonly IOrganizationService service;
        public Store(IOrganizationService service) { this.service = service; }

        public Guid Create(Entity e) => service.Create(e);
        public void Update(Entity e) => service.Update(e);
        public void Delete(string table, Guid id) => service.Delete(table, id);
        public Entity Get(string table, Guid id) => service.Retrieve(table, id, new ColumnSet(true));

        public void CreateMany(string table, IEnumerable<Entity> rows)
        {
            foreach (var part in Chunk(rows))
                service.Execute(new CreateMultipleRequest { Targets = new EntityCollection(part) { EntityName = table } });
        }

        /// <summary>Writing first locks the row, so a second caller waits and then reads the new values.</summary>
        public Entity Lock(string table, Guid id)
        {
            Update(new Entity(table, id) { ["ewt_lockstamp"] = Guid.NewGuid().ToString("N") });
            return Get(table, id);
        }

        public List<Entity> All(string table, string[]? columns, params (string Column, object Value)[] equal)
        {
            var q = new QueryExpression(table) { ColumnSet = columns == null ? new ColumnSet(true) : new ColumnSet(columns), PageInfo = new PagingInfo { Count = 5000, PageNumber = 1 } };
            foreach (var (column, value) in equal) q.Criteria.AddCondition(column, ConditionOperator.Equal, value);
            return Read(q);
        }

        /// <summary>From the first value up to, but not including, the second.</summary>
        public List<Entity> Between(string table, string[]? columns, string column, DateTime from, DateTime before)
        {
            var q = new QueryExpression(table) { ColumnSet = columns == null ? new ColumnSet(true) : new ColumnSet(columns), PageInfo = new PagingInfo { Count = 5000, PageNumber = 1 } };
            q.Criteria.AddCondition(column, ConditionOperator.GreaterEqual, from);
            q.Criteria.AddCondition(column, ConditionOperator.LessThan, before);
            return Read(q);
        }

        public List<Entity> AllIn<T>(string table, string[]? columns, string column, IEnumerable<T> values) where T : notnull
        {
            var result = new List<Entity>();
            foreach (var part in Chunk(values))
            {
                var q = new QueryExpression(table) { ColumnSet = columns == null ? new ColumnSet(true) : new ColumnSet(columns), PageInfo = new PagingInfo { Count = 5000, PageNumber = 1 } };
                q.Criteria.AddCondition(column, ConditionOperator.In, part.Cast<object>().ToArray());
                result.AddRange(Read(q));
            }
            return result;
        }

        private List<Entity> Read(QueryExpression q)
        {
            var rows = new List<Entity>();
            while (true)
            {
                var page = service.RetrieveMultiple(q);
                rows.AddRange(page.Entities);
                if (!page.MoreRecords) return rows;
                q.PageInfo.PageNumber++;
                q.PageInfo.PagingCookie = page.PagingCookie;
            }
        }

        private static IEnumerable<List<T>> Chunk<T>(IEnumerable<T> source)
        {
            var list = source.ToList();
            for (var i = 0; i < list.Count; i += Batch) yield return list.GetRange(i, Math.Min(Batch, list.Count - i));
        }
    }

    internal static class EntityText
    {
        public static T Read<T>(this Entity e, string column) => e.GetAttributeValue<T>(column);
        /// <summary>Choice values are 256030000 plus the position in the enum.</summary>
        public static OptionSetValue Choice(Enum value) => new OptionSetValue(256030000 + Convert.ToInt32(value));
        public static T Choice<T>(this Entity e, string column) where T : struct =>
            (T)Enum.ToObject(typeof(T), (e.GetAttributeValue<OptionSetValue>(column)?.Value ?? 256030000) - 256030000);
        public static string? Cut(string? s, int max) => s != null && s.Length > max ? s.Substring(0, max) : s;
    }
}
