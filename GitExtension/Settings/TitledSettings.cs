// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace GitExtension.Settings;

// The toolkit's text and choice settings only show their description, as the input's label. These
// show their label as a title with the description under it, as its toggle setting does.

/// <summary>A text box with a title and description.</summary>
internal sealed partial class TitledTextSetting(string key, string label, string description, string defaultValue)
    : TextSetting(key, label, description, defaultValue)
{
    public override Dictionary<string, object> ToDictionary() => SettingLayout.WithTitle(Label, Description, new()
    {
        { "type", "Input.Text" },
        { "id", Key },
        { "value", Value ?? string.Empty },
        { "placeholder", Placeholder },
    });
}

/// <summary>A dropdown with a title and description. The first choice is the default.</summary>
internal sealed partial class TitledChoiceSetting(string key, string label, string description, List<ChoiceSetSetting.Choice> choices)
    : Setting<string>(key, label, description, choices[0].Value)
{
    public IReadOnlyList<ChoiceSetSetting.Choice> Choices => choices;

    public override Dictionary<string, object> ToDictionary() => SettingLayout.WithTitle(Label, Description, new()
    {
        { "type", "Input.ChoiceSet" },
        { "id", Key },
        { "choices", choices },
        { "value", Value ?? string.Empty },
    });

    public override void Update(JsonObject payload)
    {
        if (payload[Key] is { } value)
        {
            Value = value.GetValue<string>();
        }
    }

    public override string ToState() => $"{JsonValue.Create(Key).ToJsonString()}: {JsonValue.Create(Value ?? string.Empty).ToJsonString()}";
}

internal static class SettingLayout
{
    /// <summary>Adaptive Card elements for a title, a description in smaller gray text, and an input.</summary>
    public static Dictionary<string, object> WithTitle(string title, string description, Dictionary<string, object> input) => new()
    {
        { "type", "Container" },
        { "spacing", "Large" },
        {
            "items", new List<Dictionary<string, object>>
            {
                new()
                {
                    { "type", "TextBlock" },
                    { "text", title },
                    { "weight", "Bolder" },
                    { "wrap", true },
                },
                new()
                {
                    { "type", "TextBlock" },
                    { "text", EscapeMarkdown(description) },
                    { "isSubtle", true },
                    { "size", "Small" },
                    { "spacing", "None" },
                    { "wrap", true },
                },
                input,
            }
        },
    };

    // Text blocks are Markdown, where the \\ of a network path would show as one
    private static string EscapeMarkdown(string text) => text.Replace("\\", "\\\\", StringComparison.Ordinal);
}
