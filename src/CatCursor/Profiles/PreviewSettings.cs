using System.Text.Json;
using System.Text.Json.Serialization;

namespace CatCursor.WinUI;

internal sealed record Pet(string Id, string Name, string Kind)
{
    internal static readonly Pet[] Catalog =
    [
        new("midnight", "Полночь", "Кот"),
        new("marmalade", "Мармелад", "Кот"),
        new("tuxedo", "Смокинг", "Кот"),
        new("calico", "Трёхцветная", "Кошка"),
        new("siamese", "Сиамская", "Кошка"),
        new("smoke", "Дымок", "Кот"),
        new("fox", "Лисёнок", "Лиса"),
        new("bunny", "Снежок", "Кролик"),
        new("bear", "Медвежонок", "Медведь"),
        new("puppy", "Щенок", "Собака"),
        new("santa", "Санта", "Кот"),
        new("frog", "Лягушка", "Эмодзи"),
    ];

    public string ImagePath(bool tile = false) => Path.Combine(AppContext.BaseDirectory, "Assets", "Pets", Id + (tile ? "-tile.png" : ".png"));
}

internal enum PreviewTheme { System, Light, Dark }

internal sealed record PetBehavior(
    [property: JsonConverter(typeof(PreviewSettings.ToyConverter))] Plaything Toy = Plaything.none,
    [property: JsonConverter(typeof(PreviewSettings.EnabledOptionConverter))] bool AllowSleep = true);

internal sealed record PreviewSettings(string PetId = "midnight", int Size = 100, int Opacity = 100, int Frames = 60,
    PreviewTheme Theme = PreviewTheme.System, bool DetailedSliders = false, Dictionary<string, JsonElement>? Styles = null,
    int PreviewFrames = 0, bool LaserPointer = true, bool HideWhenTyping = true,
    [property: JsonConverter(typeof(PreviewSettings.AnimationRateConverter))] int AnimationFrames = 30,
    [property: JsonConverter(typeof(PreviewSettings.EnabledOptionConverter))] bool CacheRun = true,
    [property: JsonConverter(typeof(PreviewSettings.EnabledOptionConverter))] bool AdaptiveAA = true,
    [property: JsonConverter(typeof(PreviewSettings.ToyConverter))] Plaything IdleToy = Plaything.none,
    [property: JsonConverter(typeof(PreviewSettings.EnabledOptionConverter))] bool AllowSleep = true,
    [property: JsonConverter(typeof(PreviewSettings.IdleRateConverter))] int IdleFrames = 15,
    Dictionary<string, PetBehavior>? Behaviors = null)
{
    // Profiles created before 1.6 had one default for all pets.
    internal PetBehavior Behavior => Behaviors?.GetValueOrDefault(PetId) ?? new(IdleToy, AllowSleep);

    internal PreviewSettings WithBehavior(PetBehavior value)
    {
        if (Behavior == value)
            return this;
        var updated = Behaviors is null ? [] : new Dictionary<string, PetBehavior>(Behaviors);
        updated[PetId] = value;
        return this with { Behaviors = updated };
    }

    internal PreviewSettings ResetPreferences() => new(PetId, Styles: Styles, IdleToy: IdleToy,
        AllowSleep: AllowSleep, Behaviors: Behaviors);

    internal const int MinimumSize = 36;
    internal const int MaximumSize = 150;
    internal const int MinimumOpacity = 10;
    internal const int MaximumOpacity = 100;
    internal static readonly int[] FrameRates = [30, 60, 120];
    internal static readonly int[] AnimationFrameRates = [30, 45, 60, 120];
    internal static readonly int[] IdleFrameRates = [6, 10, 15, 30];
    internal static readonly int[] PreviewFrameRates = [0, 30, 60, 120, 240];

    internal static readonly string ProfileFolder = Environment.GetEnvironmentVariable("CAT_CURSOR_WINUI_PROFILE") is { Length: > 0 } testFolder
        ? Path.GetFullPath(testFolder)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Cat Cursor", "WinUI Preview");
    private static readonly string FilePath = Path.Combine(ProfileFolder, "settings.json");

    internal static PreviewSettings Load()
    {
        try
        {
            using var stream = File.OpenRead(FilePath);
            var value = JsonSerializer.Deserialize<PreviewSettings>(stream) ?? new PreviewSettings();
            return value with
            {
                PetId = Pet.Catalog.Any(pet => pet.Id == value.PetId) ? value.PetId : Pet.Catalog[0].Id,
                Size = Math.Clamp(value.Size, MinimumSize, MaximumSize),
                Opacity = Math.Clamp(value.Opacity, MinimumOpacity, MaximumOpacity),
                Frames = FrameRates.Contains(value.Frames) ? value.Frames : 60,
                AnimationFrames = AnimationFrameRates.Contains(value.AnimationFrames) ? value.AnimationFrames : 30,
                PreviewFrames = PreviewFrameRates.Contains(value.PreviewFrames) ? value.PreviewFrames : 0,
                Theme = Enum.IsDefined(value.Theme) ? value.Theme : PreviewTheme.System,
            };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return new PreviewSettings();
        }
    }

    internal global::Style GetStyle(string id)
    {
        var preset = global::Style.Builtins.First(style => style.id == id);
        if (Styles == null || !Styles.TryGetValue(id, out var saved) || saved.ValueKind != JsonValueKind.Object)
            return preset.Copy();

        try
        {
            var data = new Dictionary<string, object>();
            foreach (var property in saved.EnumerateObject())
            {
                object? value = property.Value.ValueKind switch
                {
                    JsonValueKind.String => property.Value.GetString(),
                    JsonValueKind.Number => property.Value.GetDouble(),
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    _ => null,
                };
                if (value != null)
                    data[property.Name] = value;
            }
            var style = global::Style.FromJson(data);
            style.id = preset.id;
            style.imageFile = preset.imageFile;
            style.eyeSize = Math.Clamp(style.eyeSize, .6f, 1.4f);
            style.pupilSize = Math.Clamp(style.pupilSize, .3f, .95f);
            style.chub = Math.Clamp(style.chub, .8f, 1.35f);
            style.head = Math.Clamp(style.head, .8f, 1.25f);
            style.ears = Math.Clamp(style.ears, .5f, 1.5f);
            style.tail = Math.Clamp(style.tail, .4f, 1.3f);
            style.fluff = Math.Clamp(style.fluff, .8f, 3f);
            style.outlineWidth = Math.Clamp(style.outlineWidth, 0f, 2f);
            return style;
        }
        catch (Exception error) when (error is ArgumentException or FormatException or InvalidCastException or OverflowException)
        {
            return preset.Copy();
        }
    }

    internal PreviewSettings WithStyle(global::Style style)
    {
        var edited = Styles is null ? [] : new Dictionary<string, JsonElement>(Styles);
        edited[style.id] = JsonSerializer.SerializeToElement(style.ToJson());
        return this with { Styles = edited };
    }

    internal PreviewSettings WithoutStyle(string id)
    {
        if (Styles == null)
            return this;

        var edited = new Dictionary<string, JsonElement>(Styles);
        edited.Remove(id);
        return this with { Styles = edited };
    }

    internal bool TrySave()
    {
        string temporaryPath = Path.Combine(ProfileFolder, $"{Guid.NewGuid():N}.tmp");
        try
        {
            Directory.CreateDirectory(ProfileFolder);
            using (var stream = File.Create(temporaryPath))
                JsonSerializer.Serialize(stream, this);
            File.Move(temporaryPath, FilePath, overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(temporaryPath); }
            catch (Exception cleanupError) when (cleanupError is IOException or UnauthorizedAccessException) { }
            return false;
        }
    }

    // Invalid new options fall back individually so older saved fields are preserved.
    public sealed class ToyConverter : JsonConverter<Plaything>
    {
        public override Plaything Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String && Enum.TryParse<Plaything>(reader.GetString(), out var toy) && Enum.IsDefined(toy))
                return toy;
            reader.Skip();
            return Plaything.none;
        }

        public override void Write(Utf8JsonWriter writer, Plaything value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString());
    }

    public sealed class IdleRateConverter : JsonConverter<int>
    {
        public override int Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int rate) && IdleFrameRates.Contains(rate))
                return rate;
            reader.Skip();
            return 15;
        }

        public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options) =>
            writer.WriteNumberValue(value);
    }

    public sealed class AnimationRateConverter : JsonConverter<int>
    {
        public override int Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int rate))
                return rate;

            reader.Skip();
            return 30;
        }

        public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options) =>
            writer.WriteNumberValue(value);
    }

    public sealed class EnabledOptionConverter : JsonConverter<bool>
    {
        public override bool Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.False)
                return false;

            reader.Skip();
            return true;
        }

        public override void Write(Utf8JsonWriter writer, bool value, JsonSerializerOptions options) =>
            writer.WriteBooleanValue(value);
    }
}
