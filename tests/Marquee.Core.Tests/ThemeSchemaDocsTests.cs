using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Marquee.Core.Themes;
using Marquee.Core.Themes.Parsing;
using Marquee.Core.Themes.Schema;
using Marquee.SchemaDocs;

namespace Marquee.Core.Tests;

/// The reference and the JSON Schema the catalog generates are committed, and stay what the catalog writes today.
public class ThemeSchemaDocsTests
{
    static string Repository([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));

    [Theory]
    [InlineData("layer.fill")]
    [InlineData("layer.image")]
    [InlineData("layer.video")]
    [InlineData("layer.shader")]
    public void Background_geometry_is_optional_with_bounded_pairs_and_rotation(string owner)
    {
        var layer = JsonNode.Parse(JsonSchemaWriter.Write())!["definitions"]![owner]!;
        var required = layer["required"]!.AsArray().Select(key => key!.GetValue<string>()).ToArray();
        foreach (var key in new[] { "at", "size", "rotate" })
        {
            Assert.DoesNotContain(key, required);
            Assert.False(ThemeSchema.Background.Common.Key(key)!.Required);
        }
        Assert.Null(layer["dependencies"]);
        var properties = layer["properties"]!;
        foreach (var key in new[] { "at", "size" })
        {
            var pair = properties[key]!;
            Assert.Equal("array", pair["type"]!.GetValue<string>());
            Assert.Equal(2, pair["minItems"]!.GetValue<int>());
            Assert.Equal(2, pair["maxItems"]!.GetValue<int>());
            Assert.Equal("number", pair["items"]!["type"]!.GetValue<string>());
        }
        Assert.Null(properties["at"]!["items"]!["minimum"]);
        Assert.Null(properties["at"]!["items"]!["maximum"]);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("[0, 0]"), properties["at"]!["default"]));
        Assert.Equal(1, properties["size"]!["items"]!["minimum"]!.GetValue<double>());
        Assert.Equal(BackgroundLayer.MaxDimension, properties["size"]!["items"]!["maximum"]!.GetValue<double>());
        Assert.Null(properties["size"]!["default"]);
        Assert.Null(ThemeSchema.Background.Common.Key("size")!.Default);
        Assert.Contains("even when `at` is supplied", properties["size"]!["description"]!.GetValue<string>());
        Assert.Contains("orientation changes", properties["size"]!["description"]!.GetValue<string>());
        var rotate = properties["rotate"]!;
        Assert.Equal("number", rotate["type"]!.GetValue<string>());
        Assert.Equal(-WidgetParser.MaxRotate, rotate["minimum"]!.GetValue<double>());
        Assert.Equal(WidgetParser.MaxRotate, rotate["maximum"]!.GetValue<double>());
        Assert.Equal(0, rotate["default"]!.GetValue<double>());
        Assert.Equal(SchemaUnit.Degrees, ThemeSchema.Background.Common.Key("rotate")!.Unit);
    }

    [Fact]
    public void Graph_scale_documents_its_own_label_defaults_and_endpoint_format()
    {
        var definitions = JsonNode.Parse(JsonSchemaWriter.Write())!["definitions"]!;
        var size = definitions["graph.scale.label_style"]!["anyOf"]![1]!["properties"]!["size"]!;
        Assert.Equal(12, size["default"]!.GetValue<int>());
        Assert.Equal("12", ThemeSchema.GraphScale.Key("label_style")!.StyleDefaults["size"]);
        Assert.Contains("12 px white text", ReferenceWriter.Write());
        var format = definitions["widget.graph"]!["properties"]!["format"]!["description"]!.GetValue<string>();
        Assert.Contains("top and bottom endpoint labels", format);
        Assert.DoesNotContain("every series", format);
    }

    [Fact]
    public void Background_dimension_limit_does_not_limit_widget_sizes()
    {
        var definitions = JsonNode.Parse(JsonSchemaWriter.Write())!["definitions"]!;
        foreach (var variant in ThemeSchema.Widgets.Variants)
            Assert.Null(definitions[variant.Id]!["properties"]!["size"]!["items"]!["maximum"]);
    }

    [Theory]
    [InlineData(GeneratedDocs.ReferencePath)]
    [InlineData(GeneratedDocs.SchemaPath)]
    public void Generated_file_is_up_to_date(string path)
    {
        var expected = GeneratedDocs.Files().Single(f => f.Path == path).Content;
        var full = Path.Combine(Repository(), path);
        Assert.True(File.Exists(full) && GeneratedDocs.SameText(File.ReadAllText(full), expected),
            $"{path} is out of date with the theme schema catalog (ThemeSchema). Regenerate it from the repository's folder "
            + $"with: {GeneratedDocs.Command}");
    }

    [Fact]
    public void Json_schema_names_every_catalog_key()
    {
        var schema = JsonNode.Parse(JsonSchemaWriter.Write())!;
        var definitions = schema["definitions"]!;

        void Names(JsonNode? node, string id, IEnumerable<SchemaKey> keys)
        {
            Assert.True(node?["properties"] is JsonObject, $"layout.schema.json has no definition for '{id}'");
            var properties = node!["properties"]!.AsObject();
            foreach (var key in keys)
                Assert.True(properties.ContainsKey(key.Name), $"layout.schema.json's '{id}' doesn't name '{key.Name}'");
        }

        Names(schema, "layout", ThemeSchema.Layout.Keys);
        foreach (var block in ThemeSchema.Blocks.Where(b => b != ThemeSchema.Layout))
            Names(definitions[block.Id], block.Id, block.Keys);
        foreach (var union in ThemeSchema.Unions)
            foreach (var variant in union.Variants)
                Names(definitions[variant.Id], variant.Id, union.KeysOf(variant));
    }

    /// Every $ref points at a definition, so the schema never sends an editor to nothing.
    [Fact]
    public void Json_schema_references_resolve()
    {
        var schema = JsonNode.Parse(JsonSchemaWriter.Write())!;
        var definitions = schema["definitions"]!.AsObject();
        var refs = new List<string>();

        void Walk(JsonNode? node)
        {
            switch (node)
            {
                case JsonObject obj:
                    foreach (var (key, value) in obj)
                        if (key == "$ref") refs.Add(value!.GetValue<string>());
                        else Walk(value);
                    break;
                case JsonArray array:
                    foreach (var item in array) Walk(item);
                    break;
            }
        }

        Walk(schema);
        Assert.NotEmpty(refs);
        foreach (var target in refs)
            Assert.True(target.StartsWith("#/definitions/", StringComparison.Ordinal) && definitions.ContainsKey(target["#/definitions/".Length..]),
                $"layout.schema.json refers to {target}, which it doesn't define");
    }

    /// So VS Code's YAML extension checks the examples, and anyone who copies one gets the line too.
    [Fact]
    public void Example_themes_name_the_schema()
    {
        var themes = Directory.GetDirectories(Path.Combine(Repository(), "themes"), "example-*");
        Assert.NotEmpty(themes);
        foreach (var theme in themes)
            Assert.Equal("# yaml-language-server: $schema=../../docs/layout.schema.json",
                File.ReadLines(Path.Combine(theme, "layout.yaml")).First());
    }

    /// As the parser has it, only a line shape may be 0 wide or high: the size takes 0, then 1 unless `shape: line`.
    [Fact]
    public void Json_schema_lets_only_a_line_shape_be_0_wide()
    {
        var shape = JsonNode.Parse(JsonSchemaWriter.Write())!["definitions"]!["widget.shape"]!;
        Assert.Equal(0, shape["properties"]!["size"]!["items"]!["minimum"]!.GetValue<int>());

        var line = Assert.Single(shape["allOf"]!.AsArray(), form => form!["if"]!["properties"]!["shape"]!["const"]!.GetValue<string>() == "line");
        Assert.Equal(1, line!["else"]!["properties"]!["size"]!["items"]!["minimum"]!.GetValue<int>());
    }

    /// A hover in VS Code shows only a key's description, so it gives what the reference has columns for: the unit and
    /// range, and a default that differs by widget type.
    [Theory]
    [InlineData("widget.gauge", "start", "Where the arc starts. (degrees, -360 to 360)")]
    [InlineData("widget.graph", "points", "How many recent values span the width, one per sensor update. (2 to 600)")]
    [InlineData("widget.text", "at", "Where the widget's top-left corner goes, relative to the canvas or its group. (px)")]
    [InlineData("style.stroke", "width", "How thick the line is; 0 draws none. (px, at least 0) Default on a graph: 2.")]
    public void Json_schema_descriptions_give_units_ranges_and_defaults_by_widget_type(string id, string key, string description)
    {
        var definitions = JsonNode.Parse(JsonSchemaWriter.Write())!["definitions"]!;
        var property = definitions[id]!["properties"]![key]!;
        Assert.Equal(description, property["description"]!.GetValue<string>());
        // VS Code shows this one, with the help's `code` as code.
        Assert.Equal(description, property["markdownDescription"]?.GetValue<string>());
    }

    /// A name's limit reaches both: VS Code flags a longer name, and the reference's Values column gives the limit.
    [Fact]
    public void Docs_give_a_names_length()
    {
        var definitions = JsonNode.Parse(JsonSchemaWriter.Write())!["definitions"]!;
        Assert.Equal(64, definitions["widget.text"]!["properties"]!["name"]!["maxLength"]?.GetValue<int>());
        Assert.Equal(64, definitions["layer.fill"]!["properties"]!["name"]!["maxLength"]?.GetValue<int>());
        Assert.Contains("| `name` | text or number | up to 64 characters |", ReferenceWriter.Write());
    }

    /// A span's style offers only the keys a span may set in VS Code, each as the Style block gives it, and refuses the
    /// others as the parser does; it may also name a style. The reference lists the keys it may set.
    [Fact]
    public void Docs_give_the_keys_a_spans_style_may_set()
    {
        var definitions = JsonNode.Parse(JsonSchemaWriter.Write())!["definitions"]!;
        var key = definitions["text.span"]!["properties"]!["style"]!;
        Assert.Equal("#/definitions/text.span.style", key["allOf"]![0]!["$ref"]!.GetValue<string>());

        var forms = definitions["text.span.style"]!["anyOf"]!.AsArray();
        Assert.Equal(2, forms.Count);
        Assert.Equal("string", forms[0]!["type"]!.GetValue<string>());
        var inPlace = forms[1]!;
        Assert.Equal("object", inPlace["type"]!.GetValue<string>());
        Assert.False(inPlace["additionalProperties"]!.GetValue<bool>());
        var properties = inPlace["properties"]!.AsObject();
        Assert.Equal(ThemeSchema.TextSpan.Key("style")!.StyleKeys, properties.Select(p => p.Key));
        Assert.All(properties, p => Assert.True(JsonNode.DeepEquals(definitions["style"]!["properties"]![p.Key], p.Value), p.Key));

        Assert.Contains("| `style` | style | only `extends`, `font`, `size`, ", ReferenceWriter.Write());
    }

    /// A value widget takes a format or spans, and VS Code refuses both, as the parser does.
    [Fact]
    public void Docs_give_a_value_widget_a_format_or_spans()
    {
        var value = JsonNode.Parse(JsonSchemaWriter.Write())!["definitions"]!["widget.value"]!;
        var both = Assert.Single(value["not"]!["anyOf"]!.AsArray())!;
        Assert.Equal(["format", "spans"], both["required"]!.AsArray().Select(k => k!.GetValue<string>()));
        Assert.Equal("#/definitions/text.span", value["properties"]!["spans"]!["items"]!["$ref"]!.GetValue<string>());

        Assert.Contains("Each takes at most one of `format` and `spans`.", ReferenceWriter.Write());
    }

    [Fact]
    public void Reference_gives_defaults_by_widget_type()
    {
        var reference = ReferenceWriter.Write();
        Assert.Contains("| `width` | number (px) | at least 0 | `1`; `2` on a graph | How thick the line is; 0 draws none. |", reference);
        Assert.Contains("| `butt`; `round` on a graph |", reference);
    }
}
