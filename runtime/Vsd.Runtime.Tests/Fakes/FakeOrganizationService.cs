using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;

namespace Vsd.Runtime.Tests.Fakes
{
    /// <summary>
    /// In-memory IOrganizationService: Create / Retrieve / Update / Delete and QueryExpression with AND-ed
    /// conditions (Equal, NotEqual, LessEqual, GreaterEqual, LessThan, GreaterThan, Null, NotNull), orders and TopCount.
    /// Enough for the runtime's data access; anything else throws so gaps are visible.
    /// </summary>
    public sealed class FakeOrganizationService : IOrganizationService
    {
        private readonly Dictionary<string, Dictionary<Guid, Entity>> _tables = new Dictionary<string, Dictionary<Guid, Entity>>();

        public Func<DateTime> Now = () => DateTime.UtcNow;

        public IReadOnlyList<Entity> All(string table)
        {
            return _tables.TryGetValue(table, out var rows) ? rows.Values.Select(Clone).ToList() : new List<Entity>();
        }

        public Guid Create(Entity entity)
        {
            var id = entity.Id == Guid.Empty ? Guid.NewGuid() : entity.Id;
            var row = Clone(entity);
            row.Id = id;
            row[entity.LogicalName + "id"] = id;
            row["modifiedon"] = Now();
            row["createdon"] = Now();
            Table(entity.LogicalName)[id] = row;
            return id;
        }

        public Entity Retrieve(string entityName, Guid id, ColumnSet columnSet)
        {
            if (!Table(entityName).TryGetValue(id, out var row))
                throw new InvalidOperationException(entityName + " " + id + " does not exist.");
            return Project(row, columnSet);
        }

        public void Update(Entity entity)
        {
            if (!Table(entity.LogicalName).TryGetValue(entity.Id, out var row))
                throw new InvalidOperationException(entity.LogicalName + " " + entity.Id + " does not exist.");
            foreach (var a in entity.Attributes) row[a.Key] = a.Value;
            row["modifiedon"] = Now();
        }

        public void Delete(string entityName, Guid id) => Table(entityName).Remove(id);

        public EntityCollection RetrieveMultiple(QueryBase query)
        {
            if (!(query is QueryExpression q)) throw new NotSupportedException("Only QueryExpression is supported.");
            IEnumerable<Entity> rows = Table(q.EntityName).Values.Where(r => Matches(r, q.Criteria));
            foreach (var order in q.Orders.Reverse())
            {
                var attr = order.AttributeName;
                rows = order.OrderType == OrderType.Ascending
                    ? rows.OrderBy(r => r.Attributes.TryGetValue(attr, out var v) ? v : null, ValueComparer.Instance)
                    : rows.OrderByDescending(r => r.Attributes.TryGetValue(attr, out var v) ? v : null, ValueComparer.Instance);
            }
            if (q.TopCount.HasValue) rows = rows.Take(q.TopCount.Value);
            return new EntityCollection(rows.Select(r => Project(r, q.ColumnSet)).ToList()) { EntityName = q.EntityName };
        }

        /// <summary>Queue requests the runtime sent (AddToQueue / RemoveFromQueue); others are not supported.</summary>
        public List<OrganizationRequest> Executed { get; } = new List<OrganizationRequest>();

        public OrganizationResponse Execute(OrganizationRequest request)
        {
            if (request.RequestName != "AddToQueue" && request.RequestName != "RemoveFromQueue") throw new NotSupportedException(request.RequestName);
            Executed.Add(request);
            return new OrganizationResponse();
        }

        public void Associate(string entityName, Guid entityId, Relationship relationship, EntityReferenceCollection relatedEntities) => throw new NotSupportedException();

        public void Disassociate(string entityName, Guid entityId, Relationship relationship, EntityReferenceCollection relatedEntities) => throw new NotSupportedException();

        private Dictionary<Guid, Entity> Table(string name)
        {
            if (!_tables.TryGetValue(name, out var t)) _tables[name] = t = new Dictionary<Guid, Entity>();
            return t;
        }

        private static bool Matches(Entity row, FilterExpression filter)
        {
            if (filter == null) return true;
            var results = filter.Conditions.Select(c => Matches(row, c)).Concat(filter.Filters.Select(f => Matches(row, f)));
            return filter.FilterOperator == LogicalOperator.And ? results.All(x => x) : results.Any(x => x);
        }

        private static bool Matches(Entity row, ConditionExpression c)
        {
            row.Attributes.TryGetValue(c.AttributeName, out var actual);
            actual = Normalize(actual);
            var expected = c.Values.Count > 0 ? Normalize(c.Values[0]) : null;
            switch (c.Operator)
            {
                case ConditionOperator.Null: return actual == null;
                case ConditionOperator.NotNull: return actual != null;
                case ConditionOperator.Equal: return Same(actual, expected);
                case ConditionOperator.NotEqual: return !Same(actual, expected);
                case ConditionOperator.EndsWith: return actual is string sa && expected is string se && sa.EndsWith(se, StringComparison.Ordinal);
                case ConditionOperator.LessEqual: return actual != null && ValueComparer.Instance.Compare(actual, expected) <= 0;
                case ConditionOperator.LessThan: return actual != null && ValueComparer.Instance.Compare(actual, expected) < 0;
                case ConditionOperator.GreaterEqual: return actual != null && ValueComparer.Instance.Compare(actual, expected) >= 0;
                case ConditionOperator.GreaterThan: return actual != null && ValueComparer.Instance.Compare(actual, expected) > 0;
                default: throw new NotSupportedException("Condition operator " + c.Operator);
            }
        }

        // Dataverse string comparisons are case-insensitive.
        private static bool Same(object a, object b) =>
            a is string sa && b is string sb ? string.Equals(sa, sb, StringComparison.OrdinalIgnoreCase) : Equals(a, b);

        private static object Normalize(object v)
        {
            switch (v)
            {
                case EntityReference r: return r.Id;
                case OptionSetValue o: return o.Value;
                case Money m: return m.Value;
                default: return v;
            }
        }

        private static Entity Project(Entity row, ColumnSet columns)
        {
            var copy = new Entity(row.LogicalName, row.Id);
            foreach (var a in row.Attributes)
                if (columns == null || columns.AllColumns || columns.Columns.Contains(a.Key)) copy[a.Key] = a.Value;
            return copy;
        }

        private static Entity Clone(Entity e)
        {
            var copy = new Entity(e.LogicalName, e.Id);
            foreach (var a in e.Attributes) copy[a.Key] = a.Value;
            return copy;
        }

        private sealed class ValueComparer : IComparer<object>
        {
            public static readonly ValueComparer Instance = new ValueComparer();

            public int Compare(object x, object y)
            {
                if (x == null && y == null) return 0;
                if (x == null) return -1;
                if (y == null) return 1;
                return Comparer<object>.Default.Compare(x, y);
            }
        }
    }

    public sealed class FakeTracing : ITracingService
    {
        public readonly List<string> Lines = new List<string>();

        public void Trace(string format, params object[] args) => Lines.Add(args.Length == 0 ? format : string.Format(format, args));
    }

    public sealed class FakeServiceFactory : IOrganizationServiceFactory
    {
        private readonly IOrganizationService _service;

        public FakeServiceFactory(IOrganizationService service) { _service = service; }

        public IOrganizationService CreateOrganizationService(Guid? userId) => _service;
    }

    public sealed class FakePluginContext : IPluginExecutionContext
    {
        public int Stage { get; set; } = 40;
        public IPluginExecutionContext ParentContext { get; set; }
        public int Mode { get; set; }
        public int IsolationMode { get; set; } = 2;
        public int Depth { get; set; } = 1;
        public string MessageName { get; set; }
        public string PrimaryEntityName { get; set; }
        public Guid? RequestId { get; set; }
        public string SecondaryEntityName { get; set; }
        public ParameterCollection InputParameters { get; set; } = new ParameterCollection();
        public ParameterCollection OutputParameters { get; set; } = new ParameterCollection();
        public ParameterCollection SharedVariables { get; set; } = new ParameterCollection();
        public Guid UserId { get; set; }
        public Guid InitiatingUserId { get; set; }
        public Guid BusinessUnitId { get; set; }
        public Guid OrganizationId { get; set; }
        public string OrganizationName { get; set; }
        public Guid PrimaryEntityId { get; set; }
        public EntityImageCollection PreEntityImages { get; set; } = new EntityImageCollection();
        public EntityImageCollection PostEntityImages { get; set; } = new EntityImageCollection();
        public EntityReference OwningExtension { get; set; }
        public Guid CorrelationId { get; set; }
        public bool IsExecutingOffline { get; set; }
        public bool IsOfflinePlayback { get; set; }
        public bool IsInTransaction { get; set; } = true;
        public Guid OperationId { get; set; }
        public DateTime OperationCreatedOn { get; set; }
    }

    public sealed class FakeServiceProvider : IServiceProvider
    {
        private readonly Dictionary<Type, object> _services = new Dictionary<Type, object>();

        public FakeServiceProvider(IPluginExecutionContext context, IOrganizationService service, ITracingService tracing)
        {
            _services[typeof(IPluginExecutionContext)] = context;
            _services[typeof(IOrganizationServiceFactory)] = new FakeServiceFactory(service);
            _services[typeof(ITracingService)] = tracing;
        }

        public object GetService(Type serviceType) => _services.TryGetValue(serviceType, out var s) ? s : null;
    }
}
