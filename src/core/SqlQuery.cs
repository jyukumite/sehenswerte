using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;

namespace SehensWerte.Utils
{
    public static class SqlQuery
    {
        static public String MainQuery(string sqlQuery)
        {
            Queue<string> tokens = Tokenise(sqlQuery);
            return MainQuery(tokens);
        }

        static public String? MainTable(string sqlQuery)
        {
            Queue<string> tokens = Tokenise(sqlQuery);
            return MainTable(tokens);
        }

        static public int? LastLimit(string sqlQuery)
        {
            Queue<string> tokens = Tokenise(sqlQuery);
            return LastLimit(tokens);
        }

        static public List<string> ExtractColumnNamesFromQuery(string sqlQuery)
        {
            Queue<string> tokens = Tokenise(sqlQuery);

            List<string> columnNames = new List<string>();
            if (MainQuery(tokens).ToUpper() == "SELECT")
            {
                while (tokens.Count != 0 && peek(tokens).ToUpper() switch { "" => false, "FROM" => false, _ => true })
                {
                    columnNames.Add(ParseName(tokens));
                    if (peek(tokens) == ",")
                    {
                        next(tokens);
                    }
                }
                if (next(tokens).ToUpper() == "FROM")
                {
                    string from = next(tokens) + ".";
                    columnNames = columnNames.Select(x => x.StartsWith(from) ? x.Substring(from.Length) : x).ToList();
                }
            }

            return columnNames;
        }

        private static string? MainTable(Queue<string> tokens)
        {
            // not exhaustive!

            Queue<string>? withTokens = null;
            string withTable = "";
            string? mainTable = null;

            while (tokens.Count >= 2 && mainTable == null)
            {
                if (peek(tokens).ToUpper() == "WITH" && withTokens == null)
                {
                    next(tokens); // WITH
                    withTable = next(tokens); // name of the "with"
                    withTokens = new Queue<string>(tokens.ToArray()); // AS ( SELECT ...
                }
                if (peek(tokens) == "(")
                {
                    next(tokens);
                    skipPastClosingBracket(tokens);
                }
                else if (new string[] { "FROM", "UPDATE" }.Contains(next(tokens).ToUpper()))
                {
                    mainTable = next(tokens);
                    if (mainTable.ToLower() == withTable.ToLower())
                    {
                        // mainTable is actually a WITH table, find the innermost from (not exhaustive)
                        if (withTokens != null
                            && next(withTokens).ToUpper() == "AS"
                            && next(withTokens) == "(")
                        {
                            // find a FROM in the outermost bracket
                            bool found = false;
                            while (withTokens.Count >= 2 && !found)
                            {
                                switch (next(withTokens).ToUpper())
                                {
                                    case "(": skipPastClosingBracket(withTokens); break;
                                    case "FROM": found = true; mainTable = next(withTokens); break;
                                }
                            }
                        }
                    }
                }
            }

            return mainTable != null && Regex.IsMatch(mainTable, @"^[A-Za-z_][A-Za-z0-9_.]*$") ? mainTable : null;
        }

        private static int? LastLimit(Queue<string> tokens)
        {
            int? limit = null;
            //fixme: improve, unit test
            while (tokens.Count >= 2)
            {
                if (peek(tokens) == "(")
                {
                    next(tokens);
                    skipPastClosingBracket(tokens);
                }
                else if (next(tokens).ToUpper() == "LIMIT")
                {
                    limit = next(tokens).ToInt(0);
                }
            }
            return limit;
        }

        private static string MainQuery(Queue<string> tokens)
        {
            if (peek(tokens).ToUpper() == "BEGIN") // transaction
            {
                next(tokens); // BEGIN
                if (!next(tokens).ToUpper().StartsWith("TRAN")) return "";
                if (peek(tokens) != ";")
                {
                    next(tokens); // skip transaction name
                }
                if (next(tokens) != ";") return "";
            }

            while (tokens.Count != 0 && peek(tokens).ToUpper() == "WITH") // temporary tables
            {
                do
                {
                    // WITH temp_table AS (select 1,2,3) SELECT ...
                    next(tokens); // WITH
                    next(tokens); // name of temp table
                    if (next(tokens).ToUpper() != "AS") return "";
                    if (next(tokens).ToUpper() != "(") return "";
                    skipPastClosingBracket(tokens);
                } while (tokens.Count != 0 && peek(tokens).ToUpper() == ",");
            }
            return next(tokens);
        }

        private static string ParseName(Queue<string> tokens)
        {
            string[] hideFunctions = { "to_json" };
            StringBuilder fullClause = new StringBuilder();
            string name = "";
            while (tokens.Count != 0 && peek(tokens).ToUpper() switch { "" => false, "," => false, "FROM" => false, _ => true })
            {
                name = next(tokens, fullClause);
                if (hideFunctions.Contains(name) && peek(tokens) == "(")
                {
                    name = functionName(tokens, fullClause);
                }
                else if (name == "(")
                {
                    skipPastClosingBracket(tokens, fullClause);
                }
            }
            name = name == "(" ? fullClause.ToString() : name;
            string result;
            if (name.Length >= 2 && name[0] == '"' && name[^1] == '"')
            {
                result = name[1..^1].Replace("\"\"", "\""); // a quoted alias names the column without its quotes
            }
            else
            {
                result = Regex.Replace(name.Trim(), @"\s*([,()])\s*", "$1"); // remove extra spaces
            }
            return result;
        }

        private static string functionName(Queue<string> tokens, StringBuilder? sum = null)
        {
            string name;
            next(tokens, sum); // skip (
            name = "";
            while (tokens.Count != 0 && peek(tokens) != ")")
            {
                name = name + next(tokens, sum) + " ";
            }
            next(tokens, sum); // skip )
            return name;
        }

        private static void skipPastClosingBracket(Queue<string> tokens, StringBuilder? sum = null)
        {
            while (tokens.Count != 0 && peek(tokens) != ")")
            {
                if (next(tokens, sum) == "(")
                {
                    skipPastClosingBracket(tokens, sum);
                }
            }
            next(tokens, sum); // skip )
        }

        private static string peek(Queue<string> tokens)
        {
            string token;
            return tokens.TryPeek(out token!) ? token : "";
        }

        private static string next(Queue<string> tokens, StringBuilder? sum = null)
        {
            string token;
            token = tokens.TryDequeue(out token!) ? token : "";
            sum?.Append(token + " ");
            return token;
        }

        public static Queue<string> Tokenise(string sqlQuery)
        {
            var pattern = @"\$([A-Za-z_][A-Za-z0-9_]*|)\$[\s\S]*?\$\1\$" // dollar-quoted strings, $$..$$ or $tag$..$tag$, whose body is never SQL
                       + @"|(:[A-Za-z_][A-Za-z0-9_]*)"   // parameters, e.g. :param_name
                       + @"|[eE]?'([^']|'')*'"                // single-quoted strings, including escaped single quotes
                       + @"|""([^""]|"""")*"""           // double-quoted strings, including escaped double quotes
                       + @"|[A-Za-z_][A-Za-z0-9_.]*"     // identifiers and object/column names, like table.column
                       + @"|[-+]?(?:\d+\.\d*|\.\d+|\d+)" // numbers, including integers and decimals
                       + @"|(!=|<>|<=|>=|\-\|\-|\-=|\->>|\->|#>>|#>|%=|&&|&<|&=|&>|\*=|/=|::|:=|@@|@>|\^\-=|\|\*=|\|\||~=|\+=|<@|<\^|<<=|<<|>\^|>>=|>>)"    // operators
                       + @"|\S";                         // any single non-whitespace character as a fallback

            return new Queue<string>(
                Regex.Matches(sqlQuery, pattern)
                .Select(x => x.Value));
        }

        public static string Parameterise(string baseQuery, Dictionary<string, object?>? parameters, bool strictParameters = true)
        {
            // Insert parameters replacing named :variable callouts in the query

            var tokens = Tokenise(baseQuery);
            var result = new StringBuilder();
            var test = new HashSet<string>();
            string prevToken = " ";
            foreach (var token in tokens)
            {
                if (result.Length == 0 || token == ";" || token == ")" || token == "," || prevToken == "(")
                {
                    // concatenate without space, for readability
                }
                else
                {
                    result.Append(" ");
                }
                if (token.Length >= 2 && token[0] == ':' && (char.IsLetter(token[1]) || token[1] == '_'))
                {
                    string paramName = token.Substring(1);
                    if (!(parameters?.TryGetValue(paramName, out var paramValue) ?? false))
                    {
                        throw new ArgumentException($"Missing parameter {paramName}");
                    }
                    result.Append(PostgresEscapeParameter(paramValue));
                    test.Add(paramName);
                }
                else
                {
                    result.Append(token);
                }
                prevToken = token;
            }
            if (strictParameters && test.Count != (parameters?.Count ?? 0))
            {
                throw new ArgumentException($"Parameter count mismatch {test} unique parameters in query, {parameters?.Count} parameters");
            }
            return result.ToString();
        }

        public static string Parameterise(string baseQuery, object?[]? parameters)
        {
            // Insert parameters in order to replace positional %s callouts in the query

            if (parameters == null)
            {
                // if NULL parameters are given, return the baseQuery as it has already been %% trimmed
                return baseQuery;
            }
            int paramIndex = 0;
            var result = new StringBuilder();
            int i = 0;
            int length = baseQuery.Length;

            while (i < length - 1)
            {
                if (baseQuery[i] == '%')
                {
                    if (baseQuery[i + 1] == '%') // %%
                    {
                        result.Append('%');
                    }
                    else if (baseQuery[i + 1] == 's') // %s
                    {
                        if (parameters == null || paramIndex >= parameters.Length)
                        {
                            throw new ArgumentException("Parameter count mismatch (too few parameters)");
                        }
                        var param = parameters[paramIndex++]; // allow exception
                        result.Append(PostgresEscapeParameter(param));
                    }
                    else
                    {
                        result.Append(baseQuery[i]);
                        result.Append(baseQuery[i + 1]);
                    }
                    i += 2;
                }
                else
                {
                    result.Append(baseQuery[i]);
                    i++;
                }
            }
            if (i < length)
            {
                result.Append(baseQuery[i++]);
            }
            if (paramIndex != parameters.Length)
            {
                throw new ArgumentException("Parameter count mismatch (too many parameters)");
            }
            return result.ToString();
        }

        public static string PostgresEscapeParameter(object? param)
        {
            return param switch
            {
                null => "NULL",
                string str => PostgresEscapeString(str),
                int or double or float or decimal => Convert.ToString(param, CultureInfo.InvariantCulture) ?? "NULL",
                DateTime dateTime => $"'{dateTime:yyyy-MM-dd HH:mm:ss}'",
                Guid guid => $"UUID('{guid.ToString()}')",
                bool => (bool)param ? "True" : "False",
                _ => PostgresEscapeString(param?.ToString() ?? "NULL")
            };

            static string PostgresEscapeString(string param)
            {
                bool cr = param.Contains((char)10) || param.Contains((char)13);
                string v = param
                    .Replace("'", "''")
                    .Replace("\\", cr ? "\\\\" : "\\") // single if not E string, double if E string
                    .Replace("\n\r", "\n")
                    .Replace("\r\n", "\n")
                    .Replace("\r", "\\n")
                    .Replace("\n", "\\n");
                return $"{(cr ? "E" : "")}'{v}'";
            }
        }

        public static string UnescapeString(string value, bool unescapeBackslash = false)
        {
            string a = value.Replace("\\n", "\n").Replace("\n", "\r\n");
            return unescapeBackslash ? a.Replace("\\\\", "\\") : a;
        }

        // Under every earth radius in use, so the box always contains the km circle
        private const double GeoKmPerDegree = 111.0;

        // Bounding box in degrees round a point: bare column comparisons, so a btree index on the columns can serve it
        public static string GeoBox(string latColumn, string lonColumn, double lat, double lon, double km)
        {
            double dLat = km / GeoKmPerDegree;
            // widest at the box edge nearest the pole; a box over the pole spans every longitude
            double edgeLat = Math.Abs(lat) + dLat;
            double dLon = edgeLat >= 90 ? 180 : dLat / Math.Cos(edgeLat * Math.PI / 180);
            string result = string.Format(CultureInfo.InvariantCulture,
                "{0} between {1:F4} and {2:F4}", latColumn, lat - dLat, lat + dLat);
            double west = lon - dLon;
            double east = lon + dLon;
            if (dLon < 180 && west >= -180 && east <= 180)
            {
                result += string.Format(CultureInfo.InvariantCulture,
                    " and {0} between {1:F4} and {2:F4}", lonColumn, west, east);
            }
            else if (dLon < 180)
            {
                // over the antimeridian the box is two longitude ranges
                result += string.Format(CultureInfo.InvariantCulture,
                    " and ({0} >= {1:F4} or {0} <= {2:F4})", lonColumn,
                    west < -180 ? west + 360 : west, east > 180 ? east - 360 : east);
            }
            return result;
        }

        // Great-circle km from a point to the columns; no index can serve it, so pair it with GeoBox
        public static string GeoDistanceKm(string latColumn, string lonColumn, double lat, double lon)
        {
            // clamped: rounding puts a point's distance to itself just outside acos's domain, which postgres rejects
            return string.Format(CultureInfo.InvariantCulture,
                "(acos(least(1, greatest(-1, sin(radians({0})) * sin(radians({2:F7}))"
                + " + cos(radians({0})) * cos(radians({2:F7}))"
                + " * cos(radians({3:F7}) - radians({1}))))) * 6370.0)",
                latColumn, lonColumn, lat, lon);
        }

        // Rows within km of a point: the box finds them by index, the distance trims its corners
        public static string GeoWithin(string latColumn, string lonColumn, double lat, double lon, double km)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0} and {1} < {2:F3}",
                GeoBox(latColumn, lonColumn, lat, lon, km), GeoDistanceKm(latColumn, lonColumn, lat, lon), km);
        }
    }

    [TestClass]
    public class SqlQueryTests
    {
        [TestMethod]
        public void TestExtractColumns()
        {
            string test = @"
            begin transaction t1;
            WITH temp_table AS (select a, b, c)
            select 
                name_with_underscores_and_1_numbers_2_,
                name,
                table.name,
                table_name.name,
                table_1.col2,
                to_json(jsondate),
                count(simple.thing),
                (select count(thing) from thing where thing=true and thing>1.234 and (other thing)) as user_sessions,
                -123.456,
                5,
                0.5,
                .5,
                doc ->> 'key' as ""other_table.json_key"",
                ""say """"hi""""""
            from table_name
            things following table name
            commit tran t1;
";
            Assert.AreEqual("select", SqlQuery.MainQuery(test));

            var result = SqlQuery.ExtractColumnNamesFromQuery(test);
            CollectionAssert.AreEqual(
                result,
                new string[] {
            "name_with_underscores_and_1_numbers_2_",
            "name",
            "table.name",
            "name",
            "table_1.col2",
            "jsondate",
            "count(simple.thing)",
            "user_sessions",
            "-123.456",
            "5",
            "0.5",
            ".5",
            "other_table.json_key",
            "say \"hi\""
                });

        }

        [TestMethod]
        public void ParameteriseList()
        {
            var testCases = new[]
            {
                new
                {
                    Query = "SELECT * FROM users WHERE username = %s AND age = %s;",
                    Parameters = (object?[]?) new object[] { "bob", 25 },
                    Expected = "SELECT * FROM users WHERE username = 'bob' AND age = 25;"
                },
                new
                {
                    Query = "SELECT * FROM users WHERE username = '%% \" %%';",
                    Parameters = (object?[]?)null,
                    Expected = "SELECT * FROM users WHERE username = '%% \" %%';"
                },
                new
                {
                    Query = "SELECT * FROM table WHERE value LIKE '%%s%%' AND id = %s;",
                    Parameters = (object?[]?) new object[] { 42 },
                    Expected = "SELECT * FROM table WHERE value LIKE '%s%' AND id = 42;"
                },
                new
                {
                    Query = "INSERT INTO logs (message) VALUES (%s);",
                    Parameters = (object?[]?) new object[] { "Error occurred at % in module %s" },
                    Expected = "INSERT INTO logs (message) VALUES ('Error occurred at % in module %s');"
                },
                new
                {
                    Query = "INSERT INTO table (name, age, birthdate, active) VALUES (%s, %s, %s, %s);",
                    Parameters = (object?[]?) new object[] { "Alice", 30, new DateTime(1990, 1, 1), true },
                    Expected = "INSERT INTO table (name, age, birthdate, active) VALUES ('Alice', 30, '1990-01-01 00:00:00', True);"
                },
                new
                {
                    Query = "INSERT INTO table (name, description) VALUES (%s, %s);",
                    Parameters = (object?[]?) new object?[] { "Item", null },
                    Expected = "INSERT INTO table (name, description) VALUES ('Item', NULL);"
                },
                new
                {
                    Query = "SELECT * FROM users WHERE username = %s;",
                    Parameters = (object?[]?) new object[] { "Robert'); DROP TABLE Students" },
                    Expected = "SELECT * FROM users WHERE username = 'Robert''); DROP TABLE Students';"
                },
                new
                {
                    Query = "SELECT * FROM users WHERE username = %s;",
                    Parameters = (object?[]?) new object[] { "%%%% \" %%%%" },
                    Expected = "SELECT * FROM users WHERE username = '%%%% \" %%%%';"
                },
                new
                {
                    Query = "SELECT * FROM users WHERE username = %s AND age = %s;",
                    Parameters = (object?[]?) new object[] { "bob" },
                    Expected = "exception"
                },
                new
                {
                    Query = "SELECT * FROM users WHERE username = %s;",
                    Parameters = (object?[]?) new object[] { "bob", 25 },
                    Expected = "exception"
                },
            };

            foreach (var testCase in testCases)
            {
                string result = "";
                try
                {
                    result = SqlQuery.Parameterise(testCase.Query, testCase.Parameters);
                    Assert.AreEqual(testCase.Expected, result, $"Query: {testCase.Query}, Parameters: [{(testCase.Parameters == null ? "null" : string.Join(", ", testCase.Parameters))}]");
                }
                catch (ArgumentException)
                {
                    Assert.AreEqual(testCase.Expected, "exception");
                }
            }
        }

        [TestMethod]
        public void ParameteriseDict()
        {
            var testCases = new[]
            {
                new
                {
                    Query = "SELECT COUNT(*) FROM users WHERE username = :username AND age = :age;",
                    Parameters = new Dictionary<string, object?>
                    {
                        { "username", "bob" },
                        { "age", 25 }
                    },
                    Expected = "SELECT COUNT (*) FROM users WHERE username = 'bob' AND age = 25;"
                },
                new
                {
                    Query = "SELECT * FROM users WHERE username = ':hello';",
                    Parameters = new Dictionary<string, object?>
                    {
                        { "hello", "foo" }
                    },
                    Expected = "exception"
                },
                new
                {
                    Query = "INSERT INTO logs (message) VALUES (:message);",
                    Parameters = new Dictionary<string, object?>
                    {
                        { "message", "Error occurred at % in module %s" }
                    },
                    Expected = "INSERT INTO logs (message) VALUES ('Error occurred at % in module %s');"
                },
                new
                {
                    Query = "INSERT INTO table (name, age, birthdate, active, ageagain) VALUES (:name, :age, :birthdate, :active, :age);",
                    Parameters = new Dictionary<string, object?>
                    {
                        { "name", "Alice" },
                        { "age", 30 },
                        { "birthdate", new DateTime(1990, 1, 1) },
                        { "active", true }
                    },
                    Expected = "INSERT INTO table (name, age, birthdate, active, ageagain) VALUES ('Alice', 30, '1990-01-01 00:00:00', True, 30);"
                },
                new
                {
                    Query = "INSERT INTO table (name, description) VALUES (:name, :description);",
                    Parameters = new Dictionary<string, object?>
                    {
                        { "name", "Item" },
                        { "description", null }
                    },
                    Expected = "INSERT INTO table (name, description) VALUES ('Item', NULL);"
                },
                new
                {
                    Query = "SELECT * FROM users WHERE username = :username;",
                    Parameters = new Dictionary<string, object?>
                    {
                        { "username", "Robert'); DROP TABLE Students" }
                    },
                    Expected = "SELECT * FROM users WHERE username = 'Robert''); DROP TABLE Students';"
                },
                new
                {
                    Query = "SELECT * FROM users WHERE username = :username;",
                    Parameters = new Dictionary<string, object?>()
                    {
                        { "username", null }
                    },
                    Expected = "SELECT * FROM users WHERE username = NULL;"
                },
                new
                {
                    Query = "SELECT * FROM users WHERE username = :username AND age = :age;",
                    Parameters = new Dictionary<string, object?>
                    {
                        { "username", "bob" }
                    },
                    Expected = "exception"
                },
                new
                {
                    Query = "SELECT * FROM users WHERE username = :username;",
                    Parameters = new Dictionary<string, object?>
                    {
                        { "username", "bob" },
                        { "age", 25 }
                    },
                    Expected = "exception"
                },
            };

            foreach (var testCase in testCases)
            {
                string result = "";
                try
                {
                    result = SqlQuery.Parameterise(testCase.Query, testCase.Parameters);
                    Assert.AreEqual(testCase.Expected, result, $"Query: {testCase.Query}, Parameters: [{string.Join(", ", testCase.Parameters?.Select(x => x.Key + ":" + x.Value) ?? Enumerable.Empty<string>())}]");
                }
                catch (ArgumentException)
                {
                    Assert.AreEqual(testCase.Expected, "exception");
                }
            }
        }


        [TestMethod]
        public void TestDollarQuoting()
        {
            string sql = "select $frog$it's :not_a_param\r\n  'x'$frog$, $$plain$$, $a$ $b$ nested $b$ $a$ from t where id=:id";
            CollectionAssert.AreEqual(new List<string>
            {
                "select", "$frog$it's :not_a_param\r\n  'x'$frog$", ",", "$$plain$$", ",", "$a$ $b$ nested $b$ $a$",
                "from", "t", "where", "id", "=", ":id",
            }, SqlQuery.Tokenise(sql).ToList());

            // the body is passed through byte for byte, and its :not_a_param is neither bound nor missing
            Assert.AreEqual("select $frog$it's :not_a_param\r\n  'x'$frog$, $$plain$$, $a$ $b$ nested $b$ $a$ from t where id = 5",
                SqlQuery.Parameterise(sql, new Dictionary<string, object?> { { "id", 5 } }));

            // an unterminated quote and a positional $1 fall back to single characters, as before
            CollectionAssert.AreEqual(new List<string> { "$", "tag", "$", "open" }, SqlQuery.Tokenise("$tag$ open").ToList());
            CollectionAssert.AreEqual(new List<string> { "$", "1" }, SqlQuery.Tokenise("$1").ToList());
        }

        [TestMethod]
        public void TestTokeniser()
        {
            string test = @"
select 
    name_with_underscores_and_1_numbers_2_,
    'hel (lo' as name,
    table.name,
    table_name.name,
    table_1.col2,
    to_json(jsondate),
    count(simple.thing),
    (select count(thing) from thing where thing=true and thing>1.234 and (other thing)) as foo,
    -123.456,
    5,
    0.5,
    .5,
    E'string with 
newline and "" and ''.',
    column1 != column2,
    column3 <> column4,
    value1 := value2,
    json_data ->> 'key',
    json_data -> 'key',
    cast_column::text,
    col1 && col2,
    col3 || col4
from ""table_name""
where something='he l)lo  '
id=:id
;
# #> #>> & && &< &> -> ->> -|- << <<= <@ <^ >> >>= >^ @> @@ | ~ ~=
+= -= *= /= %= &= ^-= |*=
: :: := >= <= <> , ;

";

            var tokens = SqlQuery.Tokenise(test);

            var expectedTokens = new List<string>
            {
                "select",
                "name_with_underscores_and_1_numbers_2_", ",",
                "'hel (lo'", "as", "name", ",",
                "table.name", ",",
                "table_name.name", ",",
                "table_1.col2", ",",
                "to_json", "(", "jsondate", ")", ",",
                "count", "(", "simple.thing", ")", ",",
                "(", "select", "count", "(", "thing", ")", "from", "thing", "where", "thing", "=", "true", "and", "thing", ">", "1.234", "and", "(", "other", "thing", ")", ")", "as", "foo", ",",
                "-123.456", ",",
                "5", ",",
                "0.5", ",",
                ".5", ",",
                @"E'string with 
newline and "" and ''.'", ",",
                "column1", "!=", "column2", ",",
                "column3", "<>", "column4", ",",
                "value1", ":=", "value2", ",",
                "json_data", "->>", "'key'", ",",
                "json_data", "->", "'key'", ",",
                "cast_column", "::", "text", ",",
                "col1", "&&", "col2", ",",
                "col3", "||", "col4",
                "from", @"""table_name""",
                "where", "something", "=", "'he l)lo  '",
                "id", "=", ":id",
                ";",
                "#", "#>", "#>>", "&", "&&", "&<", "&>", "->", "->>", "-|-", "<<", "<<=", "<@", "<^", ">>", ">>=", ">^", "@>", "@@", "|", "~", "~=",
                "+=", "-=", "*=", "/=", "%=", "&=", "^-=", "|*=",
                ":", "::", ":=", ">=", "<=", "<>", ",", ";",
        };

            var tokenList = tokens.ToList();
            for (int loop = 0; loop < Math.Min(tokenList.Count, expectedTokens.Count); loop++)
            {
                Assert.AreEqual(expectedTokens[loop], tokenList[loop], $"Expected '{expectedTokens[loop]}', got '{tokenList[loop]}'.");
            }
            Assert.AreEqual(expectedTokens.Count, tokenList.Count);
        }

        [TestClass]
        public class GeoTests
        {
            [TestMethod]
            public void GeoBoxWidensLongitudeWithLatitude()
            {
                Assert.AreEqual("t.lat between -0.9009 and 0.9009 and t.lon between 9.0990 and 10.9010",
                    SqlQuery.GeoBox("t.lat", "t.lon", 0, 10, 100));
                Assert.AreEqual("lat between 59.0991 and 60.9009 and lon between 8.1475 and 11.8525",
                    SqlQuery.GeoBox("lat", "lon", 60, 10, 100));
            }

            [TestMethod]
            public void GeoBoxWrapsOverTheAntimeridian()
            {
                Assert.AreEqual("lat between -0.9009 and 0.9009 and (lon >= 178.9990 or lon <= -179.1990)",
                    SqlQuery.GeoBox("lat", "lon", 0, 179.9, 100));
                Assert.AreEqual("lat between -0.9009 and 0.9009 and (lon >= 179.1990 or lon <= -178.9990)",
                    SqlQuery.GeoBox("lat", "lon", 0, -179.9, 100));
            }

            [TestMethod]
            public void GeoBoxOverThePoleHasNoLongitudeLimit()
            {
                Assert.AreEqual("lat between 88.8991 and 90.7009", SqlQuery.GeoBox("lat", "lon", 89.8, 10, 100));
            }

            [TestMethod]
            public void GeoWithinIsTheBoxThenTheCircle()
            {
                Assert.AreEqual(
                    "lat between -0.4505 and 0.4505 and lon between 9.5495 and 10.4505"
                    + " and (acos(least(1, greatest(-1, sin(radians(lat)) * sin(radians(0.0000000))"
                    + " + cos(radians(lat)) * cos(radians(0.0000000))"
                    + " * cos(radians(10.0000000) - radians(lon))))) * 6370.0) < 50.000",
                    SqlQuery.GeoWithin("lat", "lon", 0, 10, 50));
            }
        }

        [TestClass]
        public class QueryStructureTests
        {
            [TestMethod]
            public void TestMainTable()
            {
                Assert.AreEqual("bob", SqlQuery.MainTable("SELECT foo FROM bob;"));
                Assert.AreEqual("bob", SqlQuery.MainTable("SELECT foo FROM bob WHERE foo='something';"));
                Assert.AreEqual("bob", SqlQuery.MainTable("WITH withtable AS (SELECT something FROM bob) SELECT foo FROM withtable WHERE foo='something';"));
                Assert.AreEqual("bob", SqlQuery.MainTable("WITH withtable AS (SELECT (nested brackets not real sql) FROM bob) SELECT foo FROM withtable WHERE foo='something';"));
                Assert.AreEqual("bob", SqlQuery.MainTable("UPDATE bob SET foo=42 WHERE something=true;"));
                Assert.AreEqual("schema1.bob", SqlQuery.MainTable("SELECT foo FROM schema1.bob;"));
                Assert.IsNull(SqlQuery.MainTable("SELECT foo FROM (SELECT foo FROM bob) sub;"));
                Assert.IsNull(SqlQuery.MainTable("SELECT foo FROM \"quoted table\";"));
            }
        }

        [TestClass]
        public class EscapeParameterUnitTests
        {
            [TestMethod]
            public void TestEscapeParameter()
            {
                var testCases = new List<(object? Input, string Expected)>
                {
                    (null, "NULL"),
                    ("simple string", "'simple string'"),
                    ("O'Neill", "'O''Neill'"),
                    ("string with \n newline", "E'string with \\n newline'"),
                    ("string with \r carriage return", "E'string with \\n carriage return'"),
                    ("string with \r\n both", "E'string with \\n both'"),
                    ("string with 'single quotes'", "'string with ''single quotes'''"),
                    ("string with \r carriage return and 'quotes'", "E'string with \\n carriage return and ''quotes'''"),
                    (123, "123"),
                    (-456, "-456"),
                    (123.456, "123.456"),
                    (-123.456, "-123.456"),
                    (0.0, "0"),
                    (1.23e4, "12300"),
                    (123.456m, "123.456"),
                    (-123.456m, "-123.456"),
                    (new DateTime(2021, 12, 31, 23, 59, 59), "'2021-12-31 23:59:59'"),
                    (DateTime.MinValue, "'0001-01-01 00:00:00'"),
                    (DateTime.MaxValue, "'9999-12-31 23:59:59'"),
                    (Guid.Empty, $"UUID('{Guid.Empty.ToString()}')"),
                    (new Guid("e02fa0e4-01ad-090a-c130-0d05a0008ba0"), $"UUID('e02fa0e4-01ad-090a-c130-0d05a0008ba0')"),
                    (true, "True"),
                    (false, "False"),
                    (new object(), $"'System.Object'"),
                    (new { Name = "John Doe" }, $"'{{ Name = John Doe }}'"),
                };

                foreach (var testCase in testCases)
                {
                    var result = SqlQuery.PostgresEscapeParameter(testCase.Input);
                    Assert.AreEqual(testCase.Expected, result, $"Failed for input: {testCase.Input}");
                }
            }
        }
    }
}