using System.Globalization;
using System.Collections;
using System.Resources;

namespace Marquee.Editor.Model.Tests;

[CollectionDefinition("Module resources", DisableParallelization = true)]
public class ModuleResourcesCollection { }

[Collection("Module resources")]
public class ModuleTextTests
{
    [Fact]
    public void Module_names_and_descriptions_follow_swapped_resources()
    {
        var modules = ModuleLibrary.All;
        var descriptions = modules.ToDictionary(module => module.Id, ModuleLibrary.Description);
        var original = ModuleText.ResourceManager;
        try
        {
            ModuleText.ResourceManager = new MarkedResources(original);
            foreach (var module in ModuleLibrary.All)
            {
                Assert.Equal($"[!{modules.Single(item => item.Id == module.Id).Name}!]", module.Name);
                Assert.Equal($"[!{descriptions[module.Id]}!]", ModuleLibrary.Description(module));
            }
        }
        finally { ModuleText.ResourceManager = original; }
        Assert.Equal(modules.Select(module => module.Name), ModuleLibrary.All.Select(module => module.Name));
    }

    sealed class MarkedResources(ResourceManager original) : ResourceManager
    {
        public override string? GetString(string name, CultureInfo? culture) =>
            original.GetString(name, culture) is { } text ? $"[!{text}!]" : null;
    }

    [Fact]
    public void Missing_resource_returns_its_key_without_breaking_known_resources()
    {
        Assert.Equal("MissingLabel", ModuleText.Get("MissingLabel"));
        var expected = ModuleText.ResourceManager.GetString("WidgetOpacity", CultureInfo.CurrentUICulture);
        Assert.NotNull(expected);
        Assert.Equal(expected, ModuleText.Get("WidgetOpacity"));
    }

    [Fact]
    public void Every_compiled_resource_has_text_and_is_reachable_through_the_lookup()
    {
        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
            var resources = ModuleText.ResourceManager.GetResourceSet(CultureInfo.InvariantCulture,
                createIfNotExists: true, tryParents: false);
            Assert.NotNull(resources);
            Assert.NotEmpty(resources.Cast<DictionaryEntry>());
            foreach (DictionaryEntry entry in resources)
            {
                var key = (string)entry.Key;
                var text = Assert.IsType<string>(entry.Value);
                Assert.False(string.IsNullOrWhiteSpace(text), $"{key} is empty.");
                Assert.Equal(text, ModuleText.Get(key));
            }
        }
        finally { CultureInfo.CurrentUICulture = originalCulture; }
    }
}
