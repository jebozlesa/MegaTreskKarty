using System;
using System.Collections.Generic;
using UnityEngine;

internal static class LibraryAttackCatalog
{
    private const string ResourcePath = "Library/AttackDetails";
    private static Dictionary<int, Entry> entries;

    [Serializable]
    internal sealed class Entry
    {
        public int id;
        public string icon;
        public string description;
    }

    [Serializable]
    private sealed class CatalogData
    {
        public Entry[] entries;
    }

    internal static bool TryGet(int attackId, out Entry entry)
    {
        entries ??= Load();
        return entries.TryGetValue(attackId, out entry);
    }

    private static Dictionary<int, Entry> Load()
    {
        var catalog = new Dictionary<int, Entry>();
        TextAsset asset = Resources.Load<TextAsset>(ResourcePath);
        if (asset == null)
        {
            Debug.LogError($"Missing Library attack catalog at {ResourcePath}.");
            return catalog;
        }

        CatalogData data = JsonUtility.FromJson<CatalogData>(asset.text);
        foreach (Entry entry in data.entries)
        {
            catalog.Add(entry.id, entry);
        }

        return catalog;
    }
}
