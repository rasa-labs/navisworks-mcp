using System;
using System.Globalization;
using Autodesk.Navisworks.Api;
using NavisworksMcp.Plugin.Pipe;

namespace NavisworksMcp.Plugin.NavisworksApi
{
    /// <summary>
    /// Builds a Navisworks Search from JSON conditions:
    ///   { "category": "Element", "property": "Category", "operator": "equals", "value": "Walls", "ignoreCase": true }
    /// All conditions are combined with AND. Use "or": true on a condition to start a new OR group.
    /// </summary>
    internal static class SearchBuilder
    {
        public const string OperatorHelp =
            "operators: has_category, has_property, not_has_property, equals, not_equals, contains, wildcard, less_than, less_or_equal, greater_than, greater_or_equal";

        public static Search Build(Document doc, Args args)
        {
            var conditions = args.ObjList("conditions");
            if (conditions.Count == 0)
                throw new CommandException("Provide at least one condition, e.g. {category:'Element', property:'Category', operator:'equals', value:'Walls'}. " + OperatorHelp);

            var search = new Search();

            // Scope: whole model, a set, or the current selection.
            if (args.Has("set") || args.Has("ids") || args.Bool("useCurrentSelection", false))
            {
                var scope = ItemResolver.Resolve(new CommandContext(args, Shared.Protocol.ClientLocal));
                search.Selection.CopyFrom(scope);
            }
            else
            {
                search.Selection.SelectAll();
            }

            search.Locations = SearchLocations.DescendantsAndSelf;
            search.PruneBelowMatch = args.Bool("pruneBelowMatch", true);

            foreach (var c in conditions)
            {
                var condition = BuildCondition(c);
                if (c.Bool("or", false)) condition = condition.StartGroup();
                search.SearchConditions.Add(condition);
            }
            return search;
        }

        private static SearchCondition BuildCondition(Args c)
        {
            var category = c.RequireStr("category");
            var property = c.Str("property");
            var op = (c.Str("operator") ?? (property == null ? "has_category" : "has_property")).Trim().ToLowerInvariant().Replace("-", "_").Replace(" ", "_");
            var value = c.Str("value");
            bool internalNames = c.Bool("internalNames", false);

            if (op == "has_category")
                return internalNames ? SearchCondition.HasCategoryByName(category) : SearchCondition.HasCategoryByDisplayName(category);

            if (property == null)
                throw new CommandException($"Operator '{op}' needs a 'property'. " + OperatorHelp);

            var sc = internalNames
                ? SearchCondition.HasPropertyByName(category, property)
                : SearchCondition.HasPropertyByDisplayName(category, property);

            string Need() => value ?? throw new CommandException($"Operator '{op}' needs a 'value'.");

            switch (op)
            {
                case "has_property": break;
                case "not_has_property": sc = sc.Negate(); break;
                case "equals": sc = sc.EqualValue(VariantData.FromDisplayString(Need())); break;
                case "not_equals": sc = sc.CompareWith(SearchConditionComparison.NotEqual, VariantData.FromDisplayString(Need())); break;
                case "contains": sc = sc.DisplayStringContains(Need()); break;
                case "wildcard": sc = sc.DisplayStringWildcard(Need()); break;
                case "less_than": sc = sc.CompareWith(SearchConditionComparison.NumericLessThan, Number(Need())); break;
                case "less_or_equal": sc = sc.CompareWith(SearchConditionComparison.NumericLessThanOrEqual, Number(Need())); break;
                case "greater_than": sc = sc.CompareWith(SearchConditionComparison.NumericGreaterThan, Number(Need())); break;
                case "greater_or_equal": sc = sc.CompareWith(SearchConditionComparison.NumericGreaterThanOrEqual, Number(Need())); break;
                default: throw new CommandException($"Unknown operator '{op}'. " + OperatorHelp);
            }

            if (c.Bool("ignoreCase", true) && op != "has_property" && op != "not_has_property")
                sc = sc.IgnoreStringValueCase();
            return sc;
        }

        private static VariantData Number(string s)
        {
            if (!double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                throw new CommandException($"'{s}' is not a number.");
            return VariantData.FromDouble(d);
        }
    }
}
