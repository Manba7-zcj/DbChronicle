using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using DbChronicle.Common.Enums;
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
            if (token.Kind == DdlTokenKind.Name || token.Kind == DdlTokenKind.Number)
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
                "ENGINE", "DEFAULT", "CHARSET", "CHARACTER", "COLLATE", "ROW_FORMAT", "AUTO_INCREMENT"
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
                "CONVERT", "WITH", "ALGORITHM", "LOCK", "ORDER", "COMMENT", "DISABLE", "ENABLE", "VALIDATE",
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
                ApplyCreate(model, operation, changeId, s, sink);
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
                state.Columns.Add(name);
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
                    state.Columns.Remove(name);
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
                if (!string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase))
                {
                    state.Columns.Remove(oldName);
                    state.Columns.Add(newName);
                }
                return true;
            }

            if (string.Equals(word, "MODIFY", StringComparison.OrdinalIgnoreCase))
            {
                c.Next();
                c.TakeWord("COLUMN");
                return c.ReadName() != null;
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
                    state.Columns.Remove(oldName);
                    state.Columns.Add(newName);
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
            DdlTokenStream s, List<CompileDiagnostic> sink)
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
                        state.Columns.Add(first.Value);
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

        private static void ApplyDrop(DialectDdlModel model, RawSqlOperation operation, string changeId,
            DdlTokenStream s, List<CompileDiagnostic> sink)
        {
            s.Next();
            s.TakeWord("TEMPORARY");

            if (!s.IsWord("TABLE"))
            {
                var keyword = s.Peek().Kind == DdlTokenKind.Name ? s.Peek().Value : "";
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
