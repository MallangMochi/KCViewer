using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KCViewer.Core.Types;

public class CsvDateConverter : JsonConverter<DateTime>
{
	public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
	{
		string? raw = reader.GetString();

		if (raw is null) return new();

		return DateTimeHelper.CSVStringToTime(raw);
	}

	public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options)
	{
		// Fork (74식 #719): the format Read parses; "yyyy-MM-dd" could not be read back
		writer.WriteStringValue(DateTimeHelper.TimeToCSVString(value));
	}
}
