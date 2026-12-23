using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core;

namespace MigrationGuard.Corpus;

/// <summary>
/// What decides whether a finding is true, besides the rule and the database (docs/plans/evidence/PLAN.md, decision 3):
/// the kind of the operation and a few features, such as
/// <c>AddColumnOperation; default=now(); message=5d41402a; table=existing; type=date</c>. Findings of one shape get one verdict. The features are computed here and not taken from the rules, because a rule
/// that is wrong about an operation must not hide it. The text of the finding is one of them: when a rule says something
/// else, its old verdicts do not fit any more.
/// </summary>
/// <remarks>A shape has no text of the project: a type or an expression that is not a well-known one becomes a hash.</remarks>
internal static partial class OperationShape
{
    public static string Of(Diagnostic finding, MigrationInfo migration, int? operation, AnalysisContext context)
    {
        var features = new SortedDictionary<string, string>(StringComparer.Ordinal);
        string kind = "unknown";
        if (operation is { } index)
        {
            MigrationOperation subject = migration.UpOperations[index];
            kind = subject.GetType().Name;
            features = Features(finding.RuleId, migration, index, subject, context);
        }

        // Only the history of the column tells whether it has a default, so somebody has to read it for every column.
        if (finding.RuleId == RuleIds.MC0019)
            features["column"] = Hash(string.Join(' ', VariablePart().Matches(finding.Message).Select(name => name.Value)));

        features["message"] = Digest(VariablePart().Replace($"{finding.Message}\n{finding.SafeAlternative}", ""), 8);
        return string.Join("; ", features.Select(feature => $"{feature.Key}={feature.Value}").Prepend(kind));
    }

    private static SortedDictionary<string, string> Features(
        string rule, MigrationInfo migration, int index, MigrationOperation subject, AnalysisContext context)
    {
        var names = NamesBefore(migration, index);
        var features = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (TableOf(subject) is not null)
            features["table"] = names.StateOf(subject);

        switch (rule, subject)
        {
            case (RuleIds.MC0001, DropColumnOperation drop):
                features["column"] = names.StateOf(drop, drop.Name);
                break;
            case (RuleIds.MC0002, RenameColumnOperation rename):
                features["column"] = names.StateOf(rename, rename.Name);
                break;
            case (RuleIds.MC0002, RenameTableOperation rename):
                bool newName = rename.NewName is not null && rename.NewName != rename.Name;
                bool newSchema = rename.NewSchema is not null && rename.NewSchema != rename.Schema;
                features["change"] = (newName, newSchema) switch
                {
                    (true, true) => "name and schema",
                    (true, false) => "name",
                    _ => "schema",
                };
                break;
            case (RuleIds.MC0003 or RuleIds.MC0018, _):
                bool nonBlocking = subject.FindAnnotation(context.Provider.NonBlockingIndexAnnotation ?? "")?.Value is true;
                features["build"] = nonBlocking ? "non-blocking" : "plain";
                if (nonBlocking && rule == RuleIds.MC0003)
                    features["before"] = LockBefore(migration, subject, context);
                features["transaction"] = context.TransactionOf(migration, subject).Count == 1 ? "alone" : "shared";
                break;
            case (RuleIds.MC0004, _):
                features["check"] = NotNullCheckBefore(migration, index);
                if (subject is AlterColumnOperation notNull)
                    features["type"] = TypeChange(notNull, context.Provider);
                break;
            case (RuleIds.MC0005, AlterColumnOperation alter):
                features["from"] = Type(alter.OldColumn, context.Provider);
                features["to"] = Type(alter, context.Provider);
                // Only the model of the project knows the type then, so somebody has to look it up for every column.
                if (StoreTypeOf(alter, context.Provider) is null)
                    features["column"] = Hash($"{alter.Schema} {alter.Table} {alter.Name}");
                break;
            case (RuleIds.MC0006, AddForeignKeyOperation key):
                features["column"] = key.Columns.All(column => names.StateOf(key, column) == Names.New) ? Names.New : Names.Existing;
                features["principal"] = names.StateOf((key.PrincipalSchema, key.PrincipalTable));
                break;
            case (RuleIds.MC0007, _):
                features["schema-change"] = SchemaChangeAround(migration, subject, context);
                // Which table raw SQL changes is not known. Where it can be a new one, somebody has to read it.
                if (subject is SqlOperation sql)
                {
                    features["sql"] = names.MentionsNewTable(sql.Sql) ? Hash(sql.Sql) : "existing tables";
                    if (sql.SuppressTransaction)
                        features["transaction"] = "none";
                }

                break;
            case (RuleIds.MC0008, _):
                features["schema-change"] = migration.UpOperations.Where((op, i) =>
                    IsSchemaChange(op) && NamesBefore(migration, i).StateOf(op) != Names.New).Any()
                    ? "existing tables" : "no";
                if (features["schema-change"] == "no" && features.GetValueOrDefault("table") == Names.New)
                    AddWhatElseIsTouched(features, migration);
                break;
            case (RuleIds.MC0009, _):
                features["down"] = Down(migration, subject);
                break;
            case (RuleIds.MC0010, _):
                // Only then the message has its hint.
                features["creates-index"] = migration.UpOperations.OfType<SqlOperation>().Any(op => CreateIndex().IsMatch(op.Sql ?? "")) ? "yes" : "no";
                break;
            case (RuleIds.MC0011, AddColumnOperation add):
                features["default"] = string.IsNullOrEmpty(add.DefaultValueSql) ? "constant" : Expression(add.DefaultValueSql);
                features["type"] = Type(add, context.Provider);
                break;
            case (RuleIds.MC0017, CreateIndexOperation wide):
                features["columns"] = $"{wide.Columns.Length}";
                break;
        }

        return features;
    }

    /// <summary>Whether the lock of a schema change is held while the data changes: it is when the schema change comes first.</summary>
    private static string SchemaChangeAround(MigrationInfo migration, MigrationOperation dataChange, AnalysisContext context)
    {
        IReadOnlyList<TransactionOperation> transaction = context.TransactionOf(migration, dataChange);
        if (!transaction.Any(o => IsSchemaChange(o.Operation)))
            return "no";

        TransactionOperation[] later = [.. transaction.SkipWhile(o => !(IsSchemaChange(o.Operation) && IsOnExistingTable(o)))];
        if (later.Length == 0)
            return "new tables";
        if (later.Any(IsDataChange))
            return "before";

        // Raw SQL can change the schema before the data change, and data after the schema change.
        IEnumerable<TransactionOperation> earlier = transaction.TakeWhile(o => !IsDataChange(o));
        string[] sql = [.. earlier.Concat(later).Select(o => o.Operation).OfType<SqlOperation>().Select(operation => operation.Sql)];
        if (sql.Length > 0)
            return Hash(string.Join('\n', sql));

        return later.Any(o => o.Operation is UpdateDataOperation or DeleteDataOperation) ? "between data changes" : "after";

        bool IsDataChange(TransactionOperation o) => ReferenceEquals(o.Operation, dataChange);
    }

    /// <summary>A migration that starts with a new table can still lock one that is in use.</summary>
    private static void AddWhatElseIsTouched(SortedDictionary<string, string> features, MigrationInfo migration)
    {
        if (migration.UpOperations.Where((op, i) => NamesBefore(migration, i).HasExistingParent(op)).Any())
            features["schema-change"] = "parent of a new table";

        MigrationOperation[] onExisting = [.. migration.UpOperations.Where((op, i) =>
            op is InsertDataOperation or UpdateDataOperation or DeleteDataOperation && NamesBefore(migration, i).StateOf(op) != Names.New)];
        string[] sql = [.. migration.UpOperations.OfType<SqlOperation>().Select(op => op.Sql)];
        if (sql.Length > 0)
            features["data"] = Hash(string.Join('\n', sql));
        else if (onExisting.Length > 0)
            features["data"] = onExisting.All(op => op is InsertDataOperation) ? "inserted" : "changed";
    }

    /// <summary>The first operation of the transaction that can lock an existing table before an online build starts. What raw
    /// SQL locks is in its text only, so then somebody has to read it.</summary>
    private static string LockBefore(MigrationInfo migration, MigrationOperation online, AnalysisContext context)
    {
        var texts = new List<string>();
        foreach (TransactionOperation earlier in context.TransactionOf(migration, online))
        {
            if (ReferenceEquals(earlier.Operation, online))
                break;

            if (earlier.Operation is SqlOperation sql)
            {
                texts.Add(sql.Sql);
            }
            else if (IsOnExistingTable(earlier))
            {
                string kind = earlier.Operation.GetType().Name.Replace("Operation", "", StringComparison.Ordinal).ToLowerInvariant();
                if (texts.Count == 0)
                    return kind;
                texts.Add(kind);
                break;
            }
        }

        return texts.Count == 0 ? "nothing" : Hash(string.Join('\n', texts));
    }

    private static bool IsOnExistingTable(TransactionOperation earlier)
    {
        int index = earlier.Migration.UpOperations.TakeWhile(operation => !ReferenceEquals(operation, earlier.Operation)).Count();
        Names names = NamesBefore(earlier.Migration, index);
        return earlier.Operation is not InsertDataOperation // locks its own rows only
            && TableOf(earlier.Operation) is not null
            && (names.StateOf(earlier.Operation) != Names.New || names.HasExistingParent(earlier.Operation));
    }

    /// <summary>PostgreSQL needs no scan when a constraint already proves it, which is what the advice says.</summary>
    private static string NotNullCheckBefore(MigrationInfo migration, int index)
    {
        string[] checks = [.. migration.UpOperations.Take(index)
            .Select(op => op switch
            {
                SqlOperation sql => sql.Sql,
                AddCheckConstraintOperation check => check.Sql,
                _ => null,
            })
            .OfType<string>()
            .Where(sql => sql.Contains("IS NOT NULL", StringComparison.OrdinalIgnoreCase))];
        return checks.Length == 0 ? "no" : Hash(string.Join('\n', checks));
    }

    /// <summary>Whether Down destroys what the backfill wrote depends on names, rows, values and raw SQL, so somebody has to
    /// read each.</summary>
    private static string Down(MigrationInfo migration, MigrationOperation backfill)
    {
        MigrationOperation[] operations = [.. migration.DownOperations, backfill];
        IEnumerable<string> parts = operations.Select(Describe);
        // The text of raw SQL already tells a migration from every other one.
        if (!operations.OfType<SqlOperation>().Any())
            parts = parts.Concat(operations.Select(Rows));
        return Hash(string.Join('\n', parts));
    }

    private static string Rows(MigrationOperation operation) => operation switch
    {
        UpdateDataOperation update => $"{Text(update.KeyValues)}: {Text(update.Values)}",
        DeleteDataOperation delete => Text(delete.KeyValues),
        _ => "",
    };

    private static string Text(object?[,] values) => string.Join(' ', values.Cast<object?>()
        .Select(value => value is null ? "null" : Convert.ToString(value, CultureInfo.InvariantCulture)));

    private static string Describe(MigrationOperation operation) => operation switch
    {
        SqlOperation sql => sql.Sql,
        DropColumnOperation drop => $"{drop.GetType().Name} {drop.Schema} {drop.Table} {drop.Name}",
        UpdateDataOperation update => $"{update.GetType().Name} {update.Schema} {update.Table} {string.Join(' ', update.Columns ?? [])}",
        _ => $"{operation.GetType().Name} {TableOf(operation)}",
    };

    private static bool IsSchemaChange(MigrationOperation op) =>
        TableOf(op) is not null && op is not (InsertDataOperation or UpdateDataOperation or DeleteDataOperation);

    /// <summary>Null when the operation is not about a table. The name is null when the migration does not give it: EF Core
    /// lets an index be dropped or renamed without its table.</summary>
    public static (string? Schema, string? Name)? TableOf(MigrationOperation operation) => operation switch
    {
        ITableMigrationOperation table => (table.Schema, table.Table),
        DropIndexOperation index => (index.Schema, index.Table),
        RenameIndexOperation index => (index.Schema, index.Table),
        _ => null,
    };

    private static string TypeChange(AlterColumnOperation alter, ProviderProfile provider) =>
        (StoreTypeOf(alter.OldColumn, provider), StoreTypeOf(alter, provider)) switch
        {
            (null, null) => alter.OldColumn.ClrType == alter.ClrType ? "same" : "changed",
            (null, _) or (_, null) => "not named",
            ({ } before, { } after) => Normalize(before) == Normalize(after) ? "same" : "changed",
        };

    /// <summary>Null when only the model of the project knows it.</summary>
    private static string? StoreTypeOf(ColumnOperation column, ProviderProfile provider) =>
        column.ColumnType is { Length: > 0 } named ? named : provider.DefaultColumnType(column);

    /// <summary>The type of the column, or the one the provider gives a column whose type the migration does not name.</summary>
    private static string Type(ColumnOperation column, ProviderProfile provider)
    {
        if (StoreTypeOf(column, provider) is { } type)
            return TypeName(type) + (column.ColumnType is { Length: > 0 } ? "" : " by default");

        // Null only in an operation that the migration made without the MigrationBuilder.
        Type? clrType = column.ClrType is { } declared ? Nullable.GetUnderlyingType(declared) ?? declared : null;
        return "not named, " + clrType switch
        {
            _ when clrType == typeof(byte[]) => "byte array",
            { Namespace: nameof(System), IsGenericType: false, IsArray: false } => clrType.Name.ToLowerInvariant(),
            _ => "other",
        };
    }

    private static string TypeName(string type)
    {
        string text = Normalize(type);
        Match match = StoreType().Match(text);
        if (!match.Success || !KnownTypes.Contains(match.Groups["name"].Value + match.Groups["zone"].Value))
            return Hash(text);

        string characterSet = match.Groups["set"].Length > 0 ? " with character set" : "";
        return text[..(text.Length - match.Groups["set"].Length)].TrimEnd() + characterSet;
    }

    private static string Expression(string expression)
    {
        string text = Normalize(expression);
        while (InParentheses().IsMatch(text))
            text = text[1..^1].Trim();

        if (Function().Match(text) is { Success: true } function)
            return function.Groups["name"].Value + (function.Groups["zone"].Success ? " at time zone utc" : "");
        if (Sequence().IsMatch(text))
            return "next value of a sequence";
        if (Literal().Match(text) is { Success: true } literal)
        {
            string cast = literal.Groups["cast"].Value;
            if (cast.Length == 0)
                return "literal";
            string type = TypeName(cast);
            return $"literal as {type}";
        }

        return Hash(text);
    }

    private static string Normalize(string text) => Spaces().Replace(text.Trim(), " ").Replace(" (", "(").ToLowerInvariant();

    /// <summary>Tells two texts apart without showing them.</summary>
    private static string Hash(string? text) => $"other-{Digest(Spaces().Replace((text ?? "").Trim(), " "), 12)}";

    public static string Digest(string text, int length) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..length];

    private static Names NamesBefore(MigrationInfo migration, int index) => new(migration.UpOperations.Take(index));

    /// <summary>Which tables and columns the migration itself made before an operation. Nobody uses those yet.</summary>
    private sealed class Names
    {
        public const string New = "new";
        public const string Existing = "existing";

        private readonly HashSet<(string? Schema, string? Table)> _created = [];
        private readonly HashSet<(string? Schema, string? Table)> _gone = [];
        private readonly HashSet<(string? Schema, string? Table, string Column)> _columns = [];

        public Names(IEnumerable<MigrationOperation> operations)
        {
            foreach (MigrationOperation operation in operations)
            {
                switch (operation)
                {
                    case CreateTableOperation create:
                        _created.Add((create.Schema, create.Name));
                        break;
                    case DropTableOperation drop:
                        Remove((drop.Schema, drop.Name));
                        break;
                    case RenameTableOperation rename:
                        if (Remove((rename.Schema, rename.Name)))
                            _created.Add((rename.NewSchema ?? rename.Schema, rename.NewName ?? rename.Name));
                        break;
                    case AddColumnOperation add:
                        _columns.Add((add.Schema, add.Table, add.Name));
                        break;
                }
            }

            bool Remove((string?, string?) table)
            {
                bool created = _created.Remove(table);
                if (!created)
                    _gone.Add(table);
                return created;
            }
        }

        public string StateOf(MigrationOperation operation) =>
            operation is CreateTableOperation ? New : StateOf(TableOf(operation)!.Value);

        /// <summary>The running application can still use the name of a table that a new one replaced.</summary>
        public string StateOf((string? Schema, string? Name) table) =>
            table.Name is null ? "not named"
            : !_created.Contains(table) ? Existing
            : _gone.Contains(table) ? "replaced"
            : New;

        public bool HasExistingParent(MigrationOperation operation) => operation switch
        {
            CreateTableOperation create => create.ForeignKeys.Any(key =>
                (key.PrincipalSchema, key.PrincipalTable) != (create.Schema, create.Name) && HasExistingParent(key)),
            AddForeignKeyOperation key => StateOf((key.PrincipalSchema, key.PrincipalTable)) != New,
            _ => false,
        };

        public string StateOf(ITableMigrationOperation operation, string column) =>
            StateOf((operation.Schema, operation.Table)) == New || _columns.Contains((operation.Schema, operation.Table, column))
                ? New
                : Existing;

        public bool MentionsNewTable(string? sql) => _created.Any(created =>
            created.Table is not null
            && Regex.IsMatch(sql ?? "", $@"(?<!\w){Regex.Escape(created.Table)}(?!\w)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
    }

    /// <summary>The names of the database engines, not of a project.</summary>
    private static readonly HashSet<string> KnownTypes = new(StringComparer.Ordinal)
    {
        "bigint", "bigserial", "binary", "bit", "bit varying", "blob", "bool", "boolean", "bytea", "char", "character",
        "character varying", "cidr", "citext", "date", "datetime", "datetime2", "datetimeoffset", "decimal", "double",
        "double precision", "float", "geography", "geometry", "hstore", "image", "inet", "int", "integer", "interval",
        "json", "jsonb", "longblob", "longtext", "macaddr", "mediumblob", "mediumint", "mediumtext", "money", "nchar",
        "ntext", "numeric", "nvarchar", "real", "rowversion", "serial", "smalldatetime", "smallint", "smallmoney",
        "smallserial", "text", "time", "timestamp", "timestamptz", "timetz", "tinyblob", "tinyint", "tinytext",
        "tsvector", "uniqueidentifier", "uuid", "varbinary", "varbit", "varchar", "xml", "year",
        "time with time zone", "time without time zone", "timestamp with time zone", "timestamp without time zone",
    };

    /// <summary>The form of every shape.</summary>
    [GeneratedRegex(@"\A[A-Za-z0-9_]{1,100}(; [a-z-]{1,30}=[a-z0-9_ (),.\[\]-]{1,100}){0,8}\z")]
    public static partial Regex Form();

    [GeneratedRegex(
        @"\A(?<name>[a-z][a-z0-9 ]*?)(\((max|[0-9]+( ?, ?[0-9]+)?)\))?(?<zone> with(out)? time zone)?( unsigned)?(\[\])?(?<set>( character set \w+)?( collate \w+)?)?\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex StoreType();

    [GeneratedRegex(
        """
        \A(?<name>
            now \(\) | current_timestamp(\([0-9]?\))? | current_date | (transaction|statement|clock)_timestamp \(\)
          | gen_random_uuid \(\) | uuid_generate_v4 \(\) | uuidv7 \(\) | random \(\)
          | (sys)?(utc)?(getutcdate|getdate|datetime|datetimeoffset) \(\) | newid \(\) | newsequentialid \(\)
          | utc_timestamp(\([0-9]?\))? | uuid \(\) | rand \(\)
        )(?<zone>\ at\ time\ zone\ 'utc')?\z
        """,
        RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant)]
    private static partial Regex Function();

    [GeneratedRegex(@"\A(nextval ?\([^()]*\)|next value for [^ ]+)\z", RegexOptions.CultureInvariant)]
    private static partial Regex Sequence();

    [GeneratedRegex(@"\A([+-]?[0-9]+(\.[0-9]+)?|true|false|null|n?'[^']*'(::(?<cast>[^':]+))?)\z", RegexOptions.CultureInvariant)]
    private static partial Regex Literal();

    /// <summary>The first parenthesis is closed by the last character: <c>(a)</c>, but not <c>(a) + (b)</c>.</summary>
    [GeneratedRegex(@"\A\((?>[^()]+|\((?<open>)|\)(?<-open>))*(?(open)(?!))\)\z", RegexOptions.CultureInvariant)]
    private static partial Regex InParentheses();

    [GeneratedRegex(@"\bCREATE\s+(UNIQUE\s+)?INDEX\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CreateIndex();

    /// <summary>What the rules put into their texts: a name in quotes, and in MC0010 the number of operations.</summary>
    [GeneratedRegex(@"""[^""]*""|[0-9]+(?= operation\(s\))", RegexOptions.CultureInvariant)]
    private static partial Regex VariablePart();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Spaces();
}
