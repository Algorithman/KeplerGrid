using System.Globalization;
using Avalonia.Controls;
using KeplerGrid.Validation;
using Xunit;

namespace KeplerGrid.Tests.Validation;

/// <summary>
/// The validation rule model, headless: results, the event rule, the WPF-shaped passthrough,
/// the editor rule's dispatch, and the error object's restrictive split.
/// </summary>
public class ValidationRuleTests
{
    private static readonly Column Column = new() { FieldName = "Name" };

    private sealed class TrueRule : CellValidationRule
    {
        public override CellValidationResult Validate(object? value, CultureInfo culture, CellValidationContext context) =>
            CellValidationResult.Valid;
    }

    [Fact]
    public void Results_carry_their_validity_and_content()
    {
        Assert.True(CellValidationResult.Valid.IsValid);
        Assert.Null(CellValidationResult.Valid.ErrorContent);

        var invalid = CellValidationResult.Invalid("no");
        Assert.False(invalid.IsValid);
        Assert.Equal("no", invalid.ErrorContent);
    }

    [Fact]
    public void Contexts_carry_item_column_and_editor()
    {
        var item = new object();
        var editor = new Border();
        var context = new CellValidationContext(item, Column, editor);

        Assert.Same(item, context.Item);
        Assert.Same(Column, context.Column);
        Assert.Same(editor, context.Editor);
    }

    [Fact]
    public void Rules_are_restrictive_by_default()
    {
        Assert.True(new TrueRule().IsRestrictive);
    }

    [Fact]
    public void An_event_rule_without_a_subscriber_passes()
    {
        var rule = new EventCellValidationRule();
        Assert.True(rule.Validate("x", CultureInfo.InvariantCulture, new CellValidationContext(null, Column)).IsValid);
    }

    [Fact]
    public void An_event_rule_returns_what_its_handler_wrote()
    {
        var rule = new EventCellValidationRule();
        object? receivedValue = null;
        CultureInfo? receivedCulture = null;
        rule.Validating += (_, e) =>
        {
            receivedValue = e.Value;
            receivedCulture = e.Culture;
            Assert.Same(Column, e.Context.Column);
            e.Result = CellValidationResult.Invalid("event refusal");
        };

        var result = rule.Validate("x", CultureInfo.InvariantCulture, new CellValidationContext(null, Column));

        Assert.Equal("x", receivedValue);
        Assert.Same(CultureInfo.InvariantCulture, receivedCulture);
        Assert.False(result.IsValid);
        Assert.Equal("event refusal", result.ErrorContent);
    }

    [Fact]
    public void A_passthrough_rule_without_a_check_passes()
    {
        var rule = new PassthroughCellValidationRule();
        Assert.True(rule.Validate("x", CultureInfo.InvariantCulture, new CellValidationContext(null, Column)).IsValid);
    }

    [Fact]
    public void A_passthrough_rule_passes_the_external_result_through_and_a_null_passes()
    {
        CellValidationResult? answer(CellValidationResult? result) => result;

        var passing = new PassthroughCellValidationRule((_, _) => answer(null));
        var failing = new PassthroughCellValidationRule((value, culture) =>
        {
            Assert.Equal("x", value);
            Assert.Same(CultureInfo.InvariantCulture, culture);
            return CellValidationResult.Invalid("refused");
        });

        Assert.True(passing.Validate("x", CultureInfo.InvariantCulture, new CellValidationContext(null, Column)).IsValid);
        Assert.False(failing.Validate("x", CultureInfo.InvariantCulture, new CellValidationContext(null, Column)).IsValid);
    }

    [Fact]
    public void An_editor_rule_dispatches_the_contexts_editor()
    {
        var editor = new Border();
        var seen = new Control?[] { null };

        var rule = new SpyEditorRule(seen);
        rule.Validate("x", CultureInfo.InvariantCulture, new CellValidationContext(null, Column, editor));
        Assert.Same(editor, seen[0]);
    }

    [Fact]
    public void An_editor_rule_sees_a_null_editor_without_one()
    {
        var seen = new Control?[] { new Border() };
        var rule = new SpyEditorRule(seen);
        rule.Validate("x", CultureInfo.InvariantCulture, new CellValidationContext(null, Column));
        Assert.Null(seen[0]);
    }

    private sealed class SpyEditorRule(Control?[] seen) : CellEditorValidationRule
    {
        public override CellValidationResult Validate(object? value, CultureInfo culture, CellValidationContext context, Control? cellEditor)
        {
            seen[0] = cellEditor;
            return CellValidationResult.Valid;
        }
    }

    [Fact]
    public void Errors_carry_their_rule_content_and_restriction()
    {
        var rule = new TrueRule();
        var restrictive = new CellValidationError(rule, Column, "blocked");
        Assert.Same(rule, restrictive.RuleInError);
        Assert.Same(Column, restrictive.Column);
        Assert.Equal("blocked", restrictive.ErrorContent);
        Assert.Null(restrictive.Exception);
        Assert.True(restrictive.IsRestrictive);

        var dataObject = new CellValidationError(null, Column, "only styles", null, restrictive: false);
        Assert.Null(dataObject.RuleInError);
        Assert.False(dataObject.IsRestrictive);

        var rowError = new CellValidationError(null, null, "row-level");
        Assert.Null(rowError.Column);
    }

    [Fact]
    public void The_intercept_args_replace_or_cancel()
    {
        var error = new CellValidationError(new TrueRule(), Column, "first");
        var args = new CellValidationErrorChangingEventArgs(new object(), Column, error);
        Assert.Same(Column, args.Column);
        Assert.Same(error, args.NewValidationError);
        Assert.False(args.Cancel);

        var replacement = new CellValidationError(null, Column, "second", null, restrictive: false);
        args.NewValidationError = replacement;
        Assert.Same(replacement, args.NewValidationError);

        args.Cancel = true;
        Assert.True(args.Cancel);
    }

    [Fact]
    public void The_style_property_is_declared_on_the_grid_and_inherits()
    {
        Assert.Equal("CellErrorStyle", KeplerGrid.CellErrorStyleProperty.Name);
        Assert.True(KeplerGrid.CellErrorStyleProperty.Inherits);
    }
}
