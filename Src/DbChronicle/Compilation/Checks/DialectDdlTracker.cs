using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using DbChronicle.Common.Enums;
using DbChronicle.Compilation.Dialects;
using DbChronicle.Diagnostics;
using DbChronicle.Models;
using DbChronicle.Models.Operations;

namespace DbChronicle.Compilation.Checks
{
    internal enum DdlTokenKind
    {
        Name,
        Literal,
        Number,
        Symbol,
        End
    }

    internal sealed class DdlToken
    {
        public const string UnclosedQuoteMarker = "<UNCLOSED_QUOTE>";

        public DdlTokenKind Kind { get; set; }

        public string Text { get; set; }

        public string Value { get; set; }

        public char? Quote { get; set; }

        public bool Is(string word)
        {
            return Kind == DdlTokenKind.Name && string.Equals(Value, word, StringComparison.OrdinalIgnoreCase);
        }
    }

    internal sealed class DdlTokenStream
    {
        private static readonly DdlToken EndToken = new DdlToken { Kind = DdlTokenKind.End };

        private readonly IList<DdlToken> _tokens;
        private int _pos;

        public DdlTokenStream(IList<DdlToken> tokens)
        {
            _tokens = tokens ?? new List<DdlToken>();
        }

        public DdlToken Peek()
        {
            return _pos < _tokens.Count ? _tokens[_pos] : EndToken;
        }

        public DdlToken Next()
        {
            var token = Peek();
            if (_pos < _tokens.Count)
            {
                _pos++;
            }
            return token;
        }

        public bool IsWord(string word)
        {
            return Peek().Is(word);
        }

        public bool IsWordIn(HashSet<string> words)
        {
            var token = Peek();
            return token.Kind == DdlTokenKind.Name && words.Contains(token.Value);
        }

        public bool IsSymbol(string symbol)
        {
            var token = Peek();
            return token.Kind == DdlTokenKind.Symbol && token.Text == symbol;
        }

        public bool TakeWord(string word)
        {
            if (IsWord(word))
            {
                _pos++;
                return true;
            }
            return false;
        }

        public bool TakeSymbol(string symbol)
        {
            if (IsSymbol(symbol))
            {
                _pos++;
                return true;
            }
            return false;
        }

        public string ReadName()
        {
            var token = Peek();
            if (token.Kind == DdlTokenKind.Name)
            {
                _pos++;
                return token.Value;
            }
            return null;
        }

        public string ReadWordValue()
        {
            var token = Peek();
            if (token.Kind == DdlTokenKind.Name || token.Kind == DdlTokenKind.Number
                || token.Kind == DdlTokenKind.Literal)
            {
                _pos++;
                return token.Value ?? token.Text;
            }
            return null;
        }

        public string ReadQualifiedName()
        {
            var first = ReadName();
            if (first == null)
            {
                return null;
            }
            if (IsSymbol("."))
            {
                _pos++;
                var second = ReadName();
                return second ?? first;
            }
            return first;
        }

        public IList<DdlToken> Rest()
        {
            var rest = new List<DdlToken>();
            while (_pos < _tokens.Count)
            {
                rest.Add(_tokens[_pos]);
                _pos++;
            }
            return rest;
        }
    }

    public static partial class DialectDdlTracker
    {
        internal static List<List<DdlToken>> TokenizeStatements(string sql)
        {
            var tokens = new List<DdlToken>();
            Tokenize(sql ?? "", tokens);

            var statements = new List<List<DdlToken>>();
            var current = new List<DdlToken>();
            foreach (var token in tokens)
            {
                if (token.Kind == DdlTokenKind.Symbol && token.Text == ";")
                {
                    statements.Add(current);
                    current = new List<DdlToken>();
                    continue;
                }
                current.Add(token);
            }
            statements.Add(current);
            return statements;
        }

        private static void Tokenize(string sql, List<DdlToken> tokens)
        {
            var index = 0;
            while (index < sql.Length)
            {
                var ch = sql[index];

                if (char.IsWhiteSpace(ch))
                {
                    index++;
                    continue;
                }

                if (ch == '-' && index + 1 < sql.Length && sql[index + 1] == '-')
                {
                    index = SkipLineComment(sql, index);
                    continue;
                }

                if (ch == '#')
                {
                    index = SkipLineComment(sql, index);
                    continue;
                }

                if (ch == '/' && index + 1 < sql.Length && sql[index + 1] == '*')
                {
                    index = SkipBlockComment(sql, index);
                    continue;
                }

                if (ch == '\'')
                {
                    index = ReadQuoted(sql, index, '\'', tokens, DdlTokenKind.Literal, true);
                    continue;
                }

                if (ch == '`')
                {
                    index = ReadQuoted(sql, index, '`', tokens, DdlTokenKind.Name, false);
                    continue;
                }

                if (ch == '"')
                {
                    index = ReadQuoted(sql, index, '"', tokens, DdlTokenKind.Name, true);
                    continue;
                }

                if (char.IsLetter(ch) || ch == '_' || ch == '@' || ch == '$')
                {
                    index = ReadWord(sql, index, tokens);
                    continue;
                }

                if (char.IsDigit(ch))
                {
                    index = ReadNumber(sql, index, tokens);
                    continue;
                }

                tokens.Add(new DdlToken { Kind = DdlTokenKind.Symbol, Text = ch.ToString() });
                index++;
            }
        }

        private static int SkipLineComment(string sql, int start)
        {
            var index = start;
            while (index < sql.Length && sql[index] != '\n')
            {
                index++;
            }
            return Math.Min(index + 1, sql.Length);
        }

        private static int SkipBlockComment(string sql, int start)
        {
            var end = sql.IndexOf("*/", start + 2, StringComparison.Ordinal);
            return end < 0 ? sql.Length : end + 2;
        }

        private static int ReadQuoted(string sql, int start, char quote, List<DdlToken> tokens,
            DdlTokenKind kind, bool backslashEscapes)
        {
            var unclosed = true;
            var value = new StringBuilder();
            var i = start + 1;
            while (i < sql.Length)
            {
                var ch = sql[i];
                if (backslashEscapes && ch == '\\' && i + 1 < sql.Length)
                {
                    value.Append(sql[i + 1]);
                    i += 2;
                    continue;
                }
                if (ch == quote)
                {
                    if (i + 1 < sql.Length && sql[i + 1] == quote)
                    {
                        value.Append(quote);
                        i += 2;
                        continue;
                    }
                    i++;
                    unclosed = false;
                    break;
                }
                value.Append(ch);
                i++;
            }
            var end = Math.Min(i, sql.Length);
            if (unclosed && end >= sql.Length)
            {
                tokens.Add(new DdlToken { Kind = DdlTokenKind.Symbol, Text = DdlToken.UnclosedQuoteMarker });
            }
            tokens.Add(new DdlToken
            {
                Kind = kind,
                Text = sql.Substring(start, end - start),
                Value = value.ToString(),
                Quote = quote
            });
            return end;
        }

        private static int ReadWord(string sql, int start, List<DdlToken> tokens)
        {
            var i = start;
            while (i < sql.Length)
            {
                var ch = sql[i];
                if (char.IsLetterOrDigit(ch) || ch == '_' || ch == '@' || ch == '$')
                {
                    i++;
                    continue;
                }
                break;
            }
            var text = sql.Substring(start, i - start);
            tokens.Add(new DdlToken { Kind = DdlTokenKind.Name, Text = text, Value = text });
            return i;
        }

        private static int ReadNumber(string sql, int start, List<DdlToken> tokens)
        {
            var i = start;
            while (i < sql.Length)
            {
                var ch = sql[i];
                if (char.IsLetterOrDigit(ch) || ch == '.')
                {
                    i++;
                    continue;
                }
                break;
            }
            var text = sql.Substring(start, i - start);
            tokens.Add(new DdlToken { Kind = DdlTokenKind.Number, Text = text, Value = text });
            return i;
        }

        private static readonly HashSet<string> IgnoredHeadKeywords = new HashSet<string>(new[]
        {
            "SELECT", "SET", "START", "BEGIN", "COMMIT", "ROLLBACK", "USE", "LOCK", "UNLOCK", "CALL", "DO",
            "FLUSH", "GRANT", "REVOKE", "ANALYZE", "OPTIMIZE", "HELP", "DESCRIBE", "EXPLAIN", "SHOW",
            "KILL", "CACHE", "LOAD", "PURGE", "RESET", "SLAVE", "XA", "SAVEPOINT", "RELEASE", "PREPARE",
            "EXECUTE", "DEALLOCATE", "HANDLER", "DECLARE", "WHILE", "LOOP", "REPEAT", "RETURN", "SIGNAL",
            "TRUNCATE", "WITH"
        }, StringComparer.OrdinalIgnoreCase);

        private static readonly HashSet<string> CreateNonTableObjects = new HashSet<string>(
            new[]
            {
                "INDEX", "UNIQUE", "FULLTEXT", "SPATIAL", "VIEW", "OR", "TRIGGER", "PROCEDURE", "FUNCTION",
                "DATABASE", "SCHEMA", "EVENT", "SERVER", "TABLESPACE", "DEFINER"
            }, StringComparer.OrdinalIgnoreCase);

        private static readonly HashSet<string> DropNonTableObjects = new HashSet<string>(
            new[]
            {
                "INDEX", "VIEW", "TRIGGER", "PROCEDURE", "FUNCTION", "DATABASE", "SCHEMA", "EVENT", "SERVER",
                "TABLESPACE", "ROLE", "USER"
            }, StringComparer.OrdinalIgnoreCase);

        private static readonly HashSet<string> AddNonColumnTargets = new HashSet<string>(
            new[]
            {
                "CONSTRAINT", "INDEX", "KEY", "UNIQUE", "PRIMARY", "FOREIGN", "CHECK", "FULLTEXT", "SPATIAL",
                "PARTITION"
            }, StringComparer.OrdinalIgnoreCase);

        private static readonly HashSet<string> DropNonColumnTargets = new HashSet<string>(
            new[]
            {
                "INDEX", "KEY", "CONSTRAINT", "FOREIGN", "PRIMARY", "CHECK", "PARTITION"
            }, StringComparer.OrdinalIgnoreCase);

        private static readonly HashSet<string> CreateConstraintHeads = new HashSet<string>(
            new[]
            {
                "PRIMARY", "UNIQUE", "CONSTRAINT", "FOREIGN", "CHECK", "KEY", "INDEX", "FULLTEXT", "SPATIAL"
            }, StringComparer.OrdinalIgnoreCase);

        private static readonly HashSet<string> TableOptionHeads = new HashSet<string>(
            new[]
            {
                "ENGINE", "DEFAULT", "CHARSET", "CHARACTER", "COLLATE", "ROW_FORMAT", "AUTO_INCREMENT", "COMMENT"
            }, StringComparer.OrdinalIgnoreCase);

        private static readonly HashSet<string> OtherTableOptions = new HashSet<string>(
            new[]
            {
                "AVG_ROW_LENGTH", "CHECKSUM", "COMPRESSION", "CONNECTION", "DELAY_KEY_WRITE", "ENCRYPTION",
                "INSERT_METHOD", "KEY_BLOCK_SIZE", "MAX_ROWS", "MIN_ROWS", "PASSWORD", "STATS_AUTO_RECALC",
                "STATS_PERSISTENT", "STATS_SAMPLE_PAGES", "UNION", "TABLESPACE"
            }, StringComparer.OrdinalIgnoreCase);

        private static readonly HashSet<string> KnownIgnoredClauses = new HashSet<string>(
            new[]
            {
                "CONVERT", "WITH", "ALGORITHM", "LOCK", "ORDER", "DISABLE", "ENABLE", "VALIDATE",
                "FORCE", "OWNER", "TABLESPACE"
            }, StringComparer.OrdinalIgnoreCase);

        public static void ApplyRawSql(DialectDdlModel model, RawSqlOperation operation, string changeId,
            List<CompileDiagnostic> sink)
        {
            string sql;
            if (!operation.SqlByDialect.TryGetValue(model.Dialect, out sql)
                && !operation.SqlByDialect.TryGetValue("any", out sql))
            {
                return;
            }

            foreach (var statement in TokenizeStatements(sql))
            {
                if (statement.Count == 0)
                {
                    continue;
                }

                ApplyStatement(model, operation, changeId, statement, sink);
            }
        }

        private static void ApplyStatement(DialectDdlModel model, RawSqlOperation operation, string changeId,
            List<DdlToken> statement, List<CompileDiagnostic> sink)
        {
            DialectSyntaxGuard.Check(model.Dialect, model.Version, statement, model, changeId, operation.Table, sink);

            if (statement.Any(x => x.Kind == DdlTokenKind.Symbol && x.Text == DdlToken.UnclosedQuoteMarker))
            {
                sink.Add(new CompileDiagnostic
                {
                    Code = DiagnosticCodes.DialectSyntaxUnsupported,
                    Severity = DiagnosticSeverity.Warning,
                    ChangeId = changeId,
                    Table = operation.Table,
                    Message = "语法错误：引号未闭合（反引号或字符串引号缺少结束符）"
                });
                return;
            }
            var s = new DdlTokenStream(statement);
            var head = s.Peek();
            if (head.Kind != DdlTokenKind.Name)
            {
                return;
            }

            var word = head.Value;

            if (IgnoredHeadKeywords.Contains(word))
            {
                return;
            }

            if (string.Equals(word, "ALTER", StringComparison.OrdinalIgnoreCase))
            {
                ApplyAlter(model, operation, changeId, s, sink);
                return;
            }

            if (string.Equals(word, "CREATE", StringComparison.OrdinalIgnoreCase))
            {
                ApplyCreate(model, operation, changeId, s, statement, sink);
                return;
            }

            if (string.Equals(word, "DROP", StringComparison.OrdinalIgnoreCase))
            {
                ApplyDrop(model, operation, changeId, s, sink);
                return;
            }

            if (string.Equals(word, "RENAME", StringComparison.OrdinalIgnoreCase))
            {
                ApplyRenameTable(model, operation, changeId, s, sink);
                return;
            }

            if (string.Equals(word, "COMMENT", StringComparison.OrdinalIgnoreCase))
            {
                ApplyComment(model, s);
                return;
            }

            if (string.Equals(word, "INSERT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(word, "UPDATE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(word, "DELETE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(word, "REPLACE", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

WarnUnresolved(operation, changeId, Render(statement), sink);
        }

        private static void ApplyAlter(DialectDdlModel model, RawSqlOperation operation, string changeId,
            DdlTokenStream s, List<CompileDiagnostic> sink)
        {
            s.Next();
            if (!s.TakeWord("TABLE"))
            {
                WarnUnresolved(operation, changeId, null, sink);
                return;
            }

            var table = s.ReadQualifiedName();
            if (table == null)
            {
                WarnUnresolved(operation, changeId, null, sink);
                return;
            }

            var state = model.GetOrCreate(table);
            var unresolved = false;
            foreach (var clauseTokens in SplitClauses(s.Rest()))
            {
                if (clauseTokens.Count == 0)
                {
                    continue;
                }

                if (!ApplyClause(model, state, table, new DdlTokenStream(clauseTokens)))
                {
                    unresolved = true;
                }
            }

            if (unresolved)
            {
                WarnUnresolved(operation, changeId, null, sink);
            }
        }

        private static bool ApplyClause(DialectDdlModel model, TableDdlState state, string table,
            DdlTokenStream c)
        {
            var head = c.Peek();
            if (head.Kind != DdlTokenKind.Name)
            {
                return true;
            }

            var word = head.Value;

            if (string.Equals(word, "ADD", StringComparison.OrdinalIgnoreCase))
            {
                c.Next();
                c.TakeWord("COLUMN");
                if (c.IsWordIn(AddNonColumnTargets))
                {
                    return true;
                }
                var name = c.ReadName();
                if (name == null)
                {
                    return false;
                }
                var definitionTokens = new List<DdlToken>
                {
                    new DdlToken { Kind = DdlTokenKind.Name, Value = name, Text = name }
                };
                foreach (var token in c.Rest())
                {
                    if (token.Kind == DdlTokenKind.Symbol && token.Text == ",")
                    {
                        break;
                    }
                    definitionTokens.Add(token);
                }
                state.SetColumn(ParseColumnDefinition(definitionTokens, model.Dialect));
                return true;
            }

            if (string.Equals(word, "DROP", StringComparison.OrdinalIgnoreCase))
            {
                c.Next();
                if (c.TakeWord("COLUMN"))
                {
                    var name = c.ReadName();
                    if (name == null)
                    {
                        return false;
                    }
                    state.RemoveColumn(name);
                    return true;
                }

                if (c.TakeWord("PRIMARY"))
                {
                    c.TakeWord("KEY");
                    foreach (var primaryColumn in state.PrimaryKeyColumns)
                    {
                        ColumnDefinition definition;
                        if (state.ColumnDefinitions.TryGetValue(primaryColumn, out definition))
                        {
                            definition.PrimaryKey = false;
                        }
                    }
                    state.PrimaryKeyColumns.Clear();
                    return true;
                }

                if (c.TakeWord("INDEX") || c.TakeWord("KEY"))
                {
                    var name = c.ReadName();
                    if (name == null)
                    {
                        return false;
                    }
                    state.Indexes.RemoveAll(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
                    return true;
                }

                if (c.TakeWord("FOREIGN"))
                {
                    c.TakeWord("KEY");
                    var name = c.ReadName();
                    if (name == null)
                    {
                        return false;
                    }
                    state.ForeignKeys.RemoveAll(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
                    return true;
                }

                if (c.TakeWord("CHECK"))
                {
                    var name = c.ReadName();
                    if (name == null)
                    {
                        return false;
                    }
                    state.CheckConstraints.RemoveAll(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
                    return true;
                }

                if (c.TakeWord("CONSTRAINT"))
                {
                    var name = c.ReadName();
                    if (name == null)
                    {
                        return false;
                    }
                    state.ForeignKeys.RemoveAll(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
                    state.CheckConstraints.RemoveAll(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
                    state.Indexes.RemoveAll(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
                    return true;
                }

                return c.IsWordIn(DropNonColumnTargets);
            }

            if (string.Equals(word, "CHANGE", StringComparison.OrdinalIgnoreCase))
            {
                c.Next();
                c.TakeWord("COLUMN");
                var oldName = c.ReadName();
                var newName = c.ReadName();
                if (oldName == null || newName == null)
                {
                    return false;
                }
                state.RemoveColumn(oldName);
                state.SetColumn(ParseColumnDefinition(CollectColumnTokens(newName, c), model.Dialect));
                return true;
            }

            if (string.Equals(word, "MODIFY", StringComparison.OrdinalIgnoreCase))
            {
                c.Next();
                c.TakeWord("COLUMN");
                var name = c.ReadName();
                if (name == null)
                {
                    return false;
                }
                state.SetColumn(ParseColumnDefinition(CollectColumnTokens(name, c), model.Dialect));
                return true;
            }

            if (string.Equals(word, "RENAME", StringComparison.OrdinalIgnoreCase))
            {
                c.Next();
                if (c.TakeWord("COLUMN"))
                {
                    var oldName = c.ReadName();
                    if (oldName == null || !c.TakeWord("TO"))
                    {
                        return false;
                    }
                    var newName = c.ReadName();
                    if (newName == null)
                    {
                        return false;
                    }
                    RenameColumnState(state, oldName, newName);
                    return true;
                }
                if (c.IsWord("INDEX") || c.IsWord("KEY"))
                {
                    return true;
                }
                if (c.TakeWord("TO") || c.TakeWord("AS"))
                {
                    var newName = c.ReadName();
                    if (newName == null)
                    {
                        return false;
                    }
                    RenameState(model, table, newName);
                    return true;
                }
                return false;
            }

            if (string.Equals(word, "ALTER", StringComparison.OrdinalIgnoreCase))
            {
                c.Next();
                c.TakeWord("COLUMN");
                return c.ReadName() != null;
            }
            if (string.Equals(word, "SET", StringComparison.OrdinalIgnoreCase))
            {
                c.Next();
                if (c.TakeWord("TABLESPACE"))
                {
                    var tablespaceName = c.ReadName();
                    if (tablespaceName == null)
                    {
                        return false;
                    }
                    state.Tablespace = tablespaceName;
                    return true;
                }
                return true;
            }


            if (TableOptionHeads.Contains(word))
            {
                return ApplyTableOptions(state, c);
            }

            return KnownIgnoredClauses.Contains(word);
        }

        private static bool ApplyTableOptions(TableDdlState state, DdlTokenStream c)
        {
            while (true)
            {
                var head = c.Peek();
                if (head.Kind != DdlTokenKind.Name)
                {
                    return true;
                }

                var word = head.Value;

                if (string.Equals(word, "ENGINE", StringComparison.OrdinalIgnoreCase))
                {
                    c.Next();
                    c.TakeSymbol("=");
                    var value = c.ReadWordValue();
                    if (value == null)
                    {
                        return false;
                    }
                    state.Engine = value;
                    continue;
                }

                if (string.Equals(word, "DEFAULT", StringComparison.OrdinalIgnoreCase))
                {
                    c.Next();
                    if (!c.IsWord("CHARSET") && !c.IsWord("CHARACTER") && !c.IsWord("COLLATE"))
                    {
                        return false;
                    }
                    continue;
                }

                if (string.Equals(word, "CHARSET", StringComparison.OrdinalIgnoreCase))
                {
                    c.Next();
                    if (!ApplyCharsetTail(state, c))
                    {
                        return false;
                    }
                    continue;
                }

                if (string.Equals(word, "CHARACTER", StringComparison.OrdinalIgnoreCase))
                {
                    c.Next();
                    if (!c.TakeWord("SET") && !c.TakeWord("CHARSET"))
                    {
                        return false;
                    }
                    if (!ApplyCharsetTail(state, c))
                    {
                        return false;
                    }
                    continue;
                }

                if (string.Equals(word, "COLLATE", StringComparison.OrdinalIgnoreCase))
                {
                    c.Next();
                    c.TakeSymbol("=");
                    var value = c.ReadWordValue();
                    if (value == null)
                    {
                        return false;
                    }
                    state.Collation = value;
                    continue;
                }

                if (string.Equals(word, "ROW_FORMAT", StringComparison.OrdinalIgnoreCase))
                {
                    c.Next();
                    c.TakeSymbol("=");
                    var value = c.ReadWordValue();
                    if (value == null)
                    {
                        return false;
                    }
                    state.RowFormat = value;
                    continue;
                }

                if (string.Equals(word, "AUTO_INCREMENT", StringComparison.OrdinalIgnoreCase))
                {
                    c.Next();
                    c.TakeSymbol("=");
                    if (c.Peek().Kind == DdlTokenKind.Number)
                    {
                        c.Next();
                        continue;
                    }
                    return false;
                }

                if (string.Equals(word, "COMMENT", StringComparison.OrdinalIgnoreCase))
                {
                    c.Next();
                    c.TakeSymbol("=");
                    var comment = c.ReadWordValue();
                    if (comment == null)
                    {
                        return false;
                    }
                    state.Comment = comment;
                    continue;
                }

                if (OtherTableOptions.Contains(word))
                {
                    c.Next();
                    c.TakeSymbol("=");
                    var next = c.Peek();
                    if (next.Kind == DdlTokenKind.Number || next.Kind == DdlTokenKind.Literal
                        || (next.Kind == DdlTokenKind.Name && !TableOptionHeads.Contains(next.Value)))
                    {
                        c.Next();
                    }
                    continue;
                }

                return false;
            }
        }

        private static bool ApplyCharsetOrCollate(TableDdlState state, DdlTokenStream c)
        {
            if (c.IsWord("COLLATE"))
            {
                c.Next();
                c.TakeSymbol("=");
                var value = c.ReadWordValue();
                if (value == null)
                {
                    return false;
                }
                state.Collation = value;
                return true;
            }
            c.Next();
            if (c.IsWord("SET") || c.IsWord("CHARSET"))
            {
                c.Next();
            }
            return ApplyCharsetTail(state, c);
        }

        private static bool ApplyCharsetTail(TableDdlState state, DdlTokenStream c)
        {
            c.TakeSymbol("=");
            var value = c.ReadWordValue();
            if (value == null)
            {
                return false;
            }
            state.Charset = value;
            return true;
        }

        private static void ApplyCreate(DialectDdlModel model, RawSqlOperation operation, string changeId,
            DdlTokenStream s, List<DdlToken> statement, List<CompileDiagnostic> sink)
        {
            s.Next();
            if (s.TakeWord("OR"))
            {
                s.TakeWord("REPLACE");
            }
            s.TakeWord("TEMPORARY");

            if (!s.IsWord("TABLE"))
            {
                var keyword = s.Peek().Kind == DdlTokenKind.Name ? s.Peek().Value : "";
                if (string.Equals(keyword, "CONSTRAINT", StringComparison.OrdinalIgnoreCase))
                {
                    s.Next();
                    keyword = s.Peek().Kind == DdlTokenKind.Name ? s.Peek().Value : "";
                }
                if (string.Equals(keyword, "TRIGGER", StringComparison.OrdinalIgnoreCase))
                {
                    s.Next();
                    s.TakeWord("IF");
                    s.TakeWord("NOT");
                    s.TakeWord("EXISTS");
                    var triggerName = s.ReadName();
                    var targetTable = "";
                    while (s.Peek().Kind != DdlTokenKind.End)
                    {
                        if (s.IsWord("ON"))
                        {
                            s.Next();
                            targetTable = s.ReadQualifiedName() ?? "";
                            break;
                        }
                        s.Next();
                    }
                    if (!string.IsNullOrEmpty(triggerName))
                    {
                        var sqlText = string.Join(" ", statement.Select(x => x.Text));
                        model.Triggers.Add(new TriggerDefinition
                        {
                            Name = triggerName,
                            Table = targetTable,
                            Sql = sqlText
                        });
                    }
                    return;
                }
                if (string.Equals(keyword, "FUNCTION", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(keyword, "PROCEDURE", StringComparison.OrdinalIgnoreCase))
                {
                    s.Next();
                    s.TakeWord("IF");
                    s.TakeWord("NOT");
                    s.TakeWord("EXISTS");
                    var routineName = s.ReadName();
                    if (!string.IsNullOrEmpty(routineName))
                    {
                        model.Routines.Add(routineName);
                    }
                    return;
                }
                if (string.Equals(keyword, "INDEX", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(keyword, "UNIQUE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(keyword, "FULLTEXT", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(keyword, "SPATIAL", StringComparison.OrdinalIgnoreCase))
                {
                    ApplyCreateIndex(model, s);
                    return;
                }
                if (CreateNonTableObjects.Contains(keyword))
                {
                    return;
                }
                WarnUnresolved(operation, changeId, null, sink);
                return;
            }

            s.Next();
            if (s.IsWord("IF"))
            {
                s.Next();
                if (!s.TakeWord("NOT") || !s.TakeWord("EXISTS"))
                {
                    WarnUnresolved(operation, changeId, null, sink);
                    return;
                }
            }

            var table = s.ReadQualifiedName();
            if (table == null)
            {
                WarnUnresolved(operation, changeId, null, sink);
                return;
            }

            var state = model.GetOrCreate(table);
            var unresolved = false;

            if (s.IsSymbol("("))
            {
                var inner = ReadParenthesized(s);
                foreach (var part in SplitClauses(inner))
                {
                    if (part.Count == 0)
                    {
                        continue;
                    }
                    var first = part[0];
                    if (first.Kind == DdlTokenKind.Name && !CreateConstraintHeads.Contains(first.Value))
                    {
                        state.SetColumn(ParseColumnDefinition(part, model.Dialect));
                    }
                    else if (first.Kind == DdlTokenKind.Name)
                    {
                        ParseTableConstraintPart(part, state);
                    }
                }
            }

            foreach (var clauseTokens in SplitClauses(s.Rest()))
            {
                if (clauseTokens.Count == 0)
                {
                    continue;
                }
                if (!ApplyClause(model, state, table, new DdlTokenStream(clauseTokens)))
                {
                    unresolved = true;
                }
            }

            if (unresolved)
            {
                WarnUnresolved(operation, changeId, null, sink);
            }
        }

        private static void ApplyComment(DialectDdlModel model, DdlTokenStream s)
        {
            s.Next();
            if (!s.TakeWord("ON"))
            {
                return;
            }

            var isColumn = false;
            if (!s.TakeWord("TABLE"))
            {
                if (s.TakeWord("COLUMN"))
                {
                    isColumn = true;
                }
                else
                {
                    return;
                }
            }

            var parts = new List<string>();
            while (s.Peek().Kind != DdlTokenKind.End && !s.IsWord("IS"))
            {
                var token = s.Peek();
                if (token.Kind == DdlTokenKind.Name)
                {
                    parts.Add(token.Value);
                }
                s.Next();
            }

            if (parts.Count == 0 || !s.TakeWord("IS"))
            {
                return;
            }

            var comment = s.ReadWordValue() ?? "";

            if (isColumn && parts.Count > 1)
            {
                var table = parts[parts.Count - 2];
                var columnName = parts[parts.Count - 1];
                ColumnDefinition definition;
                if (model.GetOrCreate(table).ColumnDefinitions.TryGetValue(columnName, out definition))
                {
                    definition.Comment = comment;
                }
                return;
            }

            model.GetOrCreate(parts[parts.Count - 1]).Comment = comment;
        }

        private static void ApplyCreateIndex(DialectDdlModel model, DdlTokenStream s)
        {
            var unique = false;
            var type = "";
            var head = s.Peek().Kind == DdlTokenKind.Name ? s.Peek().Value.ToUpperInvariant() : "";
            if (head == "UNIQUE")
            {
                unique = true;
                s.Next();
                if (s.IsWord("INDEX") || s.IsWord("KEY"))
                {
                    s.Next();
                }
            }
            else if (head == "FULLTEXT" || head == "SPATIAL")
            {
                type = head;
                s.Next();
                if (s.IsWord("INDEX") || s.IsWord("KEY"))
                {
                    s.Next();
                }
            }
            else
            {
                s.Next();
            }

            s.TakeWord("IF");
            s.TakeWord("NOT");
            s.TakeWord("EXISTS");
            var indexName = s.ReadName();

            var table = "";
            while (s.Peek().Kind != DdlTokenKind.End)
            {
                if (s.IsWord("ON"))
                {
                    s.Next();
                    table = s.ReadQualifiedName() ?? "";
                    break;
                }
                s.Next();
            }

            var columns = new List<string>();
            if (s.IsSymbol("("))
            {
                foreach (var token in ReadParenthesized(s))
                {
                    if (token.Kind == DdlTokenKind.Name
                        && !string.Equals(token.Value, "ASC", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(token.Value, "DESC", StringComparison.OrdinalIgnoreCase))
                    {
                        columns.Add(token.Value);
                    }
                }
            }

            if (string.IsNullOrEmpty(table))
            {
                return;
            }

            if (string.IsNullOrEmpty(indexName))
            {
                indexName = "idx_" + table + "_" + string.Join("_", columns);
            }

            var operation = new IndexOperation
            {
                Table = table,
                Action = ObjectAction.Add,
                Name = indexName,
                Unique = unique,
                Type = type
            };
            operation.Columns.AddRange(columns);
            model.GetOrCreate(table).SetIndex(operation);
        }

        private static string ReadOnTable(DdlTokenStream s)
        {
            while (s.Peek().Kind != DdlTokenKind.End)
            {
                if (s.IsWord("ON"))
                {
                    s.Next();
                    return s.ReadQualifiedName();
                }
                s.Next();
            }
            return null;
        }

        private static void ApplyDrop(DialectDdlModel model, RawSqlOperation operation, string changeId,
            DdlTokenStream s, List<CompileDiagnostic> sink)
        {
            s.Next();
            s.TakeWord("TEMPORARY");

            if (!s.IsWord("TABLE"))
            {
                var keyword = s.Peek().Kind == DdlTokenKind.Name ? s.Peek().Value : "";
                if (string.Equals(keyword, "INDEX", StringComparison.OrdinalIgnoreCase))
                {
                    s.Next();
                    s.TakeWord("IF");
                    s.TakeWord("EXISTS");
                    var indexName = s.ReadName();
                    var indexTable = ReadOnTable(s);
                    if (indexName != null && indexTable != null)
                    {
                        model.GetOrCreate(indexTable).Indexes
                            .RemoveAll(x => string.Equals(x.Name, indexName, StringComparison.OrdinalIgnoreCase));
                    }
                    return;
                }
                if (string.Equals(keyword, "TRIGGER", StringComparison.OrdinalIgnoreCase))
                {
                    s.Next();
                    s.TakeWord("IF");
                    s.TakeWord("EXISTS");
                    var triggerName = s.ReadName();
                    var triggerTable = ReadOnTable(s);
                    if (triggerName != null)
                    {
                        model.Triggers.RemoveAll(x => string.Equals(x.Name, triggerName, StringComparison.OrdinalIgnoreCase)
                            && (string.IsNullOrEmpty(triggerTable)
                                || string.Equals(x.Table, triggerTable, StringComparison.OrdinalIgnoreCase)));
                    }
                    return;
                }
                if (DropNonTableObjects.Contains(keyword))
                {
                    return;
                }
                WarnUnresolved(operation, changeId, null, sink);
                return;
            }

            s.Next();
            if (s.IsWord("IF"))
            {
                s.Next();
                s.TakeWord("EXISTS");
            }

            var table = s.ReadQualifiedName();
            if (table == null)
            {
                WarnUnresolved(operation, changeId, null, sink);
                return;
            }

            model.Remove(table);
        }

        private static void ApplyRenameTable(DialectDdlModel model, RawSqlOperation operation, string changeId,
            DdlTokenStream s, List<CompileDiagnostic> sink)
        {
            s.Next();
            if (!s.TakeWord("TABLE"))
            {
                WarnUnresolved(operation, changeId, null, sink);
                return;
            }

            while (true)
            {
                var oldName = s.ReadQualifiedName();
                if (oldName == null || !s.TakeWord("TO"))
                {
                    WarnUnresolved(operation, changeId, null, sink);
                    return;
                }
                var newName = s.ReadQualifiedName();
                if (newName == null)
                {
                    WarnUnresolved(operation, changeId, null, sink);
                    return;
                }
                RenameState(model, oldName, newName);

                if (s.IsSymbol(","))
                {
                    s.Next();
                    continue;
                }
                break;
            }
        }

        private static void RenameState(DialectDdlModel model, string oldName, string newName)
        {
            TableDdlState oldState;
            if (!model.TryGet(oldName, out oldState))
            {
                return;
            }

            model.Remove(oldName);
            var moved = new TableDdlState(newName)
            {
                Engine = oldState.Engine,
                Charset = oldState.Charset,
                Collation = oldState.Collation,
                RowFormat = oldState.RowFormat
            };
            foreach (var column in oldState.Columns)
            {
                moved.Columns.Add(column);
            }
            model.Tables[moved.Table] = moved;
        }

        private static readonly HashSet<string> ColumnConstraintWords = new HashSet<string>(new[]
        {
            "NOT", "NULL", "DEFAULT", "PRIMARY", "UNIQUE", "AUTO_INCREMENT", "AUTOINCREMENT", "GENERATED",
            "COMMENT", "REFERENCES", "CHECK", "CONSTRAINT", "COLLATE", "CHARSET", "ON", "IDENTITY", "AS"
        }, StringComparer.OrdinalIgnoreCase);

        private static List<DdlToken> CollectColumnTokens(string name, DdlTokenStream c)
        {
            var tokens = new List<DdlToken>
            {
                new DdlToken { Kind = DdlTokenKind.Name, Value = name, Text = name }
            };
            foreach (var token in c.Rest())
            {
                if (token.Kind == DdlTokenKind.Symbol && token.Text == ",")
                {
                    break;
                }
                tokens.Add(token);
            }
            return tokens;
        }

        private static void RenameColumnState(TableDdlState state, string oldName, string newName)
        {
            state.Columns.Remove(oldName);
            state.Columns.Add(newName);

            ColumnDefinition definition;
            if (state.ColumnDefinitions.TryGetValue(oldName, out definition))
            {
                state.ColumnDefinitions.Remove(oldName);
                definition.Name = newName;
                state.ColumnDefinitions[newName] = definition;
            }

            for (var i = 0; i < state.PrimaryKeyColumns.Count; i++)
            {
                if (string.Equals(state.PrimaryKeyColumns[i], oldName, StringComparison.OrdinalIgnoreCase))
                {
                    state.PrimaryKeyColumns[i] = newName;
                }
            }

            foreach (var index in state.Indexes)
            {
                for (var i = 0; i < index.Columns.Count; i++)
                {
                    if (string.Equals(index.Columns[i], oldName, StringComparison.OrdinalIgnoreCase))
                    {
                        index.Columns[i] = newName;
                    }
                }
            }

            foreach (var foreignKey in state.ForeignKeys)
            {
                for (var i = 0; i < foreignKey.Columns.Count; i++)
                {
                    if (string.Equals(foreignKey.Columns[i], oldName, StringComparison.OrdinalIgnoreCase))
                    {
                        foreignKey.Columns[i] = newName;
                    }
                }
            }
        }

        private static ColumnDefinition ParseColumnDefinition(IList<DdlToken> part, string dialect)
        {
            var column = new ColumnDefinition { Name = part[0].Value };
            var typeTokens = new List<string>();
            var index = 1;
            while (index < part.Count)
            {
                var token = part[index];
                if (token.Kind == DdlTokenKind.Name && ColumnConstraintWords.Contains(token.Value))
                {
                    break;
                }

                if (token.Kind == DdlTokenKind.Symbol && token.Text == "(")
                {
                    var numbers = new List<string>();
                    index++;
                    while (index < part.Count && !(part[index].Kind == DdlTokenKind.Symbol && part[index].Text == ")"))
                    {
                        int number;
                        if (int.TryParse(part[index].Value ?? part[index].Text, out number))
                        {
                            numbers.Add(number.ToString());
                        }
                        index++;
                    }
                    typeTokens.Add("(" + string.Join(",", numbers) + ")");
                }
                else
                {
                    typeTokens.Add(token.Value ?? token.Text);
                }
                index++;
            }

            ApplyColumnType(column, string.Join(" ", typeTokens), dialect);

            for (; index < part.Count; index++)
            {
                var token = part[index];
                if (token.Is("NOT"))
                {
                    column.Nullable = false;
                }
                else if (token.Is("NULL"))
                {
                    if (column.Nullable != false)
                    {
                        column.Nullable = true;
                    }
                }
                else if (token.Is("PRIMARY"))
                {
                    column.PrimaryKey = true;
                    column.Nullable = false;
                }
                else if (token.Is("AUTO_INCREMENT") || token.Is("AUTOINCREMENT"))
                {
                    column.AutoIncrement = true;
                }
                else if (token.Is("GENERATED"))
                {
                    column.AutoIncrement = true;
                }
                else if (token.Is("UNIQUE"))
                {
                    column.Unique = true;
                }
                else if (token.Is("DEFAULT") && index + 1 < part.Count)
                {
                    index++;
                    var value = part[index].Value ?? part[index].Text ?? "";
                    column.DefaultValue = DefaultValueSpec.Value(value);
                }
                else if (token.Is("COMMENT") && index + 1 < part.Count)
                {
                    index++;
                    column.Comment = part[index].Value ?? part[index].Text;
                }
            }

            return column;
        }

        private static void ApplyColumnType(ColumnDefinition column, string typeText, string dialect)
        {
            var text = (typeText ?? "").ToLowerInvariant().Trim();
            if (text.Length == 0)
            {
                return;
            }

            int? first = null;
            int? second = null;
            var open = text.IndexOf('(');
            if (open >= 0)
            {
                var inner = text.Substring(open + 1).TrimEnd(')');
                var parts = inner.Split(',');
                int parsed;
                if (parts.Length > 0 && int.TryParse(parts[0].Trim(), out parsed))
                {
                    first = parsed;
                }
                if (parts.Length > 1 && int.TryParse(parts[1].Trim(), out parsed))
                {
                    second = parsed;
                }
                text = text.Substring(0, open).Trim();
            }

            // 生成端与解析端共用 types.xml：从方言映射反向解析逻辑类型，
            // 避免两处硬编码漂移（如 PG SMALLINT 同时承载 Int8/Int16）。
            var mapper = TypeMapper.Load(dialect);
            LogicalType logical;
            if (mapper.TryResolveLogical(text, first, out logical))
            {
                column.Type = logical;
                if (logical == LogicalType.String || logical == LogicalType.FixedString
                    || logical == LogicalType.Binary)
                {
                    column.Length = first;
                }
                else if (logical == LogicalType.Decimal)
                {
                    column.Precision = first;
                    column.Scale = second;
                }
            }
        }

        private static bool IsConstraintHead(string word)
        {
            return string.Equals(word, "FOREIGN", StringComparison.OrdinalIgnoreCase)
                || string.Equals(word, "UNIQUE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(word, "PRIMARY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(word, "CHECK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(word, "KEY", StringComparison.OrdinalIgnoreCase)
                || string.Equals(word, "INDEX", StringComparison.OrdinalIgnoreCase)
                || string.Equals(word, "FULLTEXT", StringComparison.OrdinalIgnoreCase)
                || string.Equals(word, "SPATIAL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(word, "CONSTRAINT", StringComparison.OrdinalIgnoreCase);
        }

        private static List<string> ReadColumnList(IList<DdlToken> part, int index)
        {
            var columns = new List<string>();
            if (index >= part.Count || !(part[index].Kind == DdlTokenKind.Symbol && part[index].Text == "("))
            {
                return columns;
            }

            index++;
            var depth = 0;
            while (index < part.Count)
            {
                var token = part[index];
                if (token.Kind == DdlTokenKind.Symbol)
                {
                    if (token.Text == "(")
                    {
                        depth++;
                    }
                    else if (token.Text == ")")
                    {
                        if (depth == 0)
                        {
                            break;
                        }
                        depth--;
                    }
                }
                else if (token.Kind == DdlTokenKind.Name
                    && !string.Equals(token.Value, "ASC", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(token.Value, "DESC", StringComparison.OrdinalIgnoreCase))
                {
                    columns.Add(token.Value);
                }
                index++;
            }
            return columns;
        }

        private static void ParseTableConstraintPart(IList<DdlToken> part, TableDdlState state)
        {
            var index = 0;
            var name = "";
            if (part[index].Is("CONSTRAINT"))
            {
                index++;
                if (index < part.Count && part[index].Kind == DdlTokenKind.Name && !IsConstraintHead(part[index].Value))
                {
                    name = part[index].Value;
                    index++;
                }
            }

            if (index >= part.Count)
            {
                return;
            }

            var head = part[index];
            if (head.Is("FOREIGN"))
            {
                ParseForeignKeyPart(part, index, name, state);
            }
            else if (head.Is("CHECK"))
            {
                ParseCheckPart(part, index, name, state);
            }
            else if (head.Is("PRIMARY"))
            {
                ParsePrimaryKey(part, state);
            }
            else if (head.Is("UNIQUE") || head.Is("KEY") || head.Is("INDEX")
                || head.Is("FULLTEXT") || head.Is("SPATIAL"))
            {
                ParseIndexPart(part, index, name, state);
            }
        }

        private static void ParseIndexPart(IList<DdlToken> part, int index, string name, TableDdlState state)
        {
            var unique = false;
            var type = "";
            var head = part[index].Value.ToUpperInvariant();
            if (head == "UNIQUE")
            {
                unique = true;
                index++;
                if (index < part.Count && (part[index].Is("KEY") || part[index].Is("INDEX")))
                {
                    index++;
                }
            }
            else if (head == "FULLTEXT" || head == "SPATIAL")
            {
                type = head;
                index++;
                if (index < part.Count && (part[index].Is("KEY") || part[index].Is("INDEX")))
                {
                    index++;
                }
            }
            else if (head == "KEY" || head == "INDEX")
            {
                index++;
            }

            if (string.IsNullOrEmpty(name) && index < part.Count
                && part[index].Kind == DdlTokenKind.Name && !part[index].Is("USING"))
            {
                name = part[index].Value;
                index++;
            }

            var columns = ReadColumnList(part, index);
            if (string.IsNullOrEmpty(name))
            {
                name = "idx_" + state.Table + "_" + string.Join("_", columns);
            }

            var operation = new IndexOperation
            {
                Table = state.Table,
                Action = ObjectAction.Add,
                Name = name,
                Unique = unique,
                Type = type
            };
            operation.Columns.AddRange(columns);
            state.SetIndex(operation);
        }

        private static void ParseForeignKeyPart(IList<DdlToken> part, int index, string name, TableDdlState state)
        {
            index++;
            if (index < part.Count && part[index].Is("KEY"))
            {
                index++;
            }

            var columns = ReadColumnList(part, index);
            while (index < part.Count && !(part[index].Kind == DdlTokenKind.Symbol && part[index].Text == "("))
            {
                index++;
            }
            index++;
            while (index < part.Count && !(part[index].Kind == DdlTokenKind.Symbol && part[index].Text == ")"))
            {
                index++;
            }
            index++;

            var refTable = "";
            if (index < part.Count && part[index].Is("REFERENCES"))
            {
                index++;
            }
            if (index < part.Count && part[index].Kind == DdlTokenKind.Name)
            {
                refTable = part[index].Value;
                index++;
            }

            var refColumns = ReadColumnList(part, index);
            while (index < part.Count && !(part[index].Kind == DdlTokenKind.Symbol && part[index].Text == "("))
            {
                index++;
            }
            refColumns.Clear();
            refColumns.AddRange(ReadColumnList(part, index));

            var onDelete = "";
            var onUpdate = "";
            for (; index < part.Count - 1; index++)
            {
                if (!part[index].Is("ON"))
                {
                    continue;
                }
                if (part[index + 1].Is("DELETE"))
                {
                    onDelete = ReadActionTail(part, index + 2);
                }
                else if (part[index + 1].Is("UPDATE"))
                {
                    onUpdate = ReadActionTail(part, index + 2);
                }
            }

            if (string.IsNullOrEmpty(name))
            {
                name = "fk_" + state.Table + "_" + refTable;
            }

            var operation = new ForeignKeyOperation
            {
                Table = state.Table,
                Action = ObjectAction.Add,
                Name = name,
                RefTable = refTable,
                OnDelete = string.IsNullOrEmpty(onDelete) ? null : onDelete,
                OnUpdate = string.IsNullOrEmpty(onUpdate) ? null : onUpdate
            };
            operation.Columns.AddRange(columns);
            operation.RefColumns.AddRange(refColumns);
            state.SetForeignKey(operation);
        }

        private static string ReadActionTail(IList<DdlToken> part, int index)
        {
            var words = new List<string>();
            for (var i = index; i < part.Count && words.Count < 3; i++)
            {
                if (part[i].Kind == DdlTokenKind.Symbol && part[i].Text == ",")
                {
                    break;
                }
                if (part[i].Kind == DdlTokenKind.Name)
                {
                    words.Add(part[i].Value.ToUpperInvariant());
                }
            }
            return string.Join(" ", words);
        }

        private static void ParseCheckPart(IList<DdlToken> part, int index, string name, TableDdlState state)
        {
            index++;
            var expression = "";
            if (index < part.Count && part[index].Kind == DdlTokenKind.Symbol && part[index].Text == "(")
            {
                var tokens = new List<string>();
                var depth = 0;
                for (; index < part.Count; index++)
                {
                    var token = part[index];
                    if (token.Kind == DdlTokenKind.Symbol && token.Text == "(")
                    {
                        depth++;
                        if (depth == 1)
                        {
                            continue;
                        }
                    }
                    else if (token.Kind == DdlTokenKind.Symbol && token.Text == ")")
                    {
                        depth--;
                        if (depth == 0)
                        {
                            break;
                        }
                    }
                    tokens.Add(token.Text ?? token.Value);
                }
                expression = string.Join(" ", tokens);
            }

            if (string.IsNullOrEmpty(name))
            {
                name = "ck_" + state.Table + "_" + state.CheckConstraints.Count;
            }
            state.SetCheckConstraint(new CheckConstraintOperation
            {
                Table = state.Table,
                Action = ObjectAction.Add,
                Name = name,
                Expression = expression
            });
        }

        private static void ParsePrimaryKey(IList<DdlToken> part, TableDdlState state)
        {
            for (var i = 0; i < part.Count; i++)
            {
                if (!(part[i].Kind == DdlTokenKind.Symbol && part[i].Text == "("))
                {
                    continue;
                }

                i++;
                while (i < part.Count && !(part[i].Kind == DdlTokenKind.Symbol && part[i].Text == ")"))
                {
                    if (part[i].Kind == DdlTokenKind.Name
                        && !string.Equals(part[i].Value, "ASC", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(part[i].Value, "DESC", StringComparison.OrdinalIgnoreCase))
                    {
                        state.PrimaryKeyColumns.Add(part[i].Value);
                        var existing = state.ColumnDefinitions.ContainsKey(part[i].Value)
                            ? state.ColumnDefinitions[part[i].Value]
                            : null;
                        if (existing != null)
                        {
                            existing.PrimaryKey = true;
                        }
                    }
                    i++;
                }
                return;
            }
        }

        private static IList<DdlToken> ReadParenthesized(DdlTokenStream s)
        {
            var inner = new List<DdlToken>();
            if (!s.TakeSymbol("("))
            {
                return inner;
            }

            var depth = 1;
            while (true)
            {
                var token = s.Peek();
                if (token.Kind == DdlTokenKind.End)
                {
                    break;
                }
                s.Next();
                if (token.Kind == DdlTokenKind.Symbol)
                {
                    if (token.Text == "(")
                    {
                        depth++;
                    }
                    else if (token.Text == ")")
                    {
                        depth--;
                        if (depth == 0)
                        {
                            break;
                        }
                    }
                }
                inner.Add(token);
            }
            return inner;
        }

        private static List<List<DdlToken>> SplitClauses(IList<DdlToken> tokens)
        {
            var clauses = new List<List<DdlToken>>();
            var current = new List<DdlToken>();
            var depth = 0;

            foreach (var token in tokens)
            {
                if (token.Kind == DdlTokenKind.Symbol)
                {
                    if (token.Text == "(")
                    {
                        depth++;
                    }
                    else if (token.Text == ")")
                    {
                        depth = Math.Max(0, depth - 1);
                    }
                    else if (token.Text == "," && depth == 0)
                    {
                        clauses.Add(current);
                        current = new List<DdlToken>();
                        continue;
                    }
                }
                current.Add(token);
            }

            if (current.Count > 0 || clauses.Count == 0)
            {
                clauses.Add(current);
            }
            return clauses;
        }

        private static string Render(IList<DdlToken> tokens)
        {
            var builder = new StringBuilder();
            foreach (var token in tokens)
            {
                if (builder.Length > 0)
                {
                    builder.Append(' ');
                }
                builder.Append(token.Text);
            }
            var text = builder.ToString();
            return text.Length > 80 ? text.Substring(0, 80) + "..." : text;
        }


        private static void WarnUnresolved(RawSqlOperation operation, string changeId, string preview,
            List<CompileDiagnostic> sink)
        {
            if (preview == null)
            {
                preview = operation.Table == null ? "" : "（表 " + operation.Table + "）";
            }
            sink.Add(new CompileDiagnostic
            {
                Code = DiagnosticCodes.RawSqlStructureUnresolved,
                Severity = DiagnosticSeverity.Warning,
                ChangeId = changeId,
                Table = operation.Table,
                Message = "无法识别 rawSql 语句的结构影响，链检查已跳过该语句的结构迭代：" + preview
            });
        }
    }
}
