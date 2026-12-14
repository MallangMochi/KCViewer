using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using KCViewer.Avalonia.Translation;

namespace KCViewer.Fork;

/// <summary>
/// Fork: the viewer's own data files at the translations' address (Data/KCViewer/: the ships' default equipment, the
/// quest trackers), fetched into the data folder's KCViewer/. Their versions are one update.json for all of them
/// ({"ShipDefaultEquipment.json": 1, "QuestTrackers.json": 1}); each file writes its own entry and keeps the others.
/// </summary>
public static class ForkViewerData
{
	public static string Folder => Path.Join(DataConstants.WorkingFolder, "KCViewer");

	private static string LocalVersionPath => Path.Join(Folder, "update.json");

	private static readonly JsonSerializerOptions Reading = new()
	{
		AllowTrailingCommas = true,
		ReadCommentHandling = JsonCommentHandling.Skip,
	};

	/// <summary>The versions at the address: empty when it has none (404), an exception when they could not be read.</summary>
	public static async Task<Dictionary<string, int>> ReadRemoteVersions(HttpClient client, string repoUrl)
	{
		using HttpResponseMessage response = await client.GetAsync(repoUrl + "KCViewer/update.json");
		if (response.StatusCode is HttpStatusCode.NotFound) return [];
		response.EnsureSuccessStatusCode();
		return ParseVersions(await response.Content.ReadAsStringAsync());
	}

	public static int? LocalVersion(string file)
	{
		try
		{
			return File.Exists(LocalVersionPath) && ParseVersions(File.ReadAllText(LocalVersionPath)).TryGetValue(file, out int version)
				? version
				: null;
		}
		catch (Exception)
		{
			return null;
		}
	}

	/// <summary>This file's version, the others' kept.</summary>
	public static void WriteLocalVersion(string file, int version)
	{
		Dictionary<string, int> versions;
		try
		{
			versions = File.Exists(LocalVersionPath) ? ParseVersions(File.ReadAllText(LocalVersionPath)) : [];
		}
		catch (Exception)
		{
			versions = [];
		}

		versions[file] = version;
		Directory.CreateDirectory(Folder);
		WriteReplacing(LocalVersionPath, JsonSerializer.Serialize(versions));
	}

	public static void WriteReplacing(string path, string text)
	{
		string temporary = path + ".download";
		File.WriteAllText(temporary, text);
		File.Move(temporary, path, overwrite: true);
	}

	public static Dictionary<string, int> ParseVersions(string text)
	{
		Dictionary<string, JsonElement> raw = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(text.TrimStart('﻿'), Reading) ?? [];
		Dictionary<string, int> versions = [];
		foreach ((string name, JsonElement value) in raw)
		{
			if (value.TryGetInt32(out int version)) versions[name] = version;
		}

		return versions;
	}
}
