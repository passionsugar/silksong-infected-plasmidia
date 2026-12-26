using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using UnityEngine;

namespace InfectedPlasmidia;

/// <summary>
/// 画好的 BC7 图集。后台线程解压，进场时用 Graphics.CopyTexture 直接盖进游戏自己的贴图：
/// 精灵、动画、材质都不用换引用（SpriteAtlas 里的精灵没法单独换贴图）。
/// </summary>
internal static class TexturePack
{
    internal sealed class Entry
    {
        internal string Name = "";
        internal int W, H;
        internal byte[]? Raw;
        internal Texture2D? Tex;
        internal string? Error;
        internal Task? Job;
    }

    private static readonly Dictionary<string, Entry> all = new();

    internal static void BeginLoad(string dir)
    {
        foreach (string n in new[] { "body", "angel", "dive" })
        {
            Entry e = new() { Name = n };
            all[n] = e;
            string path = Path.Combine(dir, n + ".bc7.gz");
            e.Job = Task.Run(() => Read(e, path));
        }
    }

    private static void Read(Entry e, string path)
    {
        try
        {
            using FileStream f = File.OpenRead(path);
            using GZipStream g = new(f, CompressionMode.Decompress);
            using BinaryReader r = new(g);
            if (r.ReadInt32() != 0x58545049) // "IPTX"
            {
                throw new InvalidDataException("bad header");
            }
            e.W = r.ReadInt32();
            e.H = r.ReadInt32();
            int len = r.ReadInt32();
            if (len != e.W * e.H)
            {
                throw new InvalidDataException($"bad size {e.W}x{e.H} {len}");
            }
            byte[] raw = new byte[len];
            int at = 0;
            while (at < len)
            {
                int n = g.Read(raw, at, len - at);
                if (n <= 0)
                {
                    throw new EndOfStreamException();
                }
                at += n;
            }
            e.Raw = raw;
        }
        catch (Exception ex)
        {
            e.Error = ex.Message;
        }
    }

    /// <summary>把 name 这张画盖到 dst 上。返回结果说明（写日志用）。</summary>
    internal static string Overwrite(string name, Texture2D dst)
    {
        Entry e = all[name];
        e.Job?.Wait();
        if (e.Error != null)
        {
            return $"{name}: NOT applied, {e.Error}";
        }
        if (dst.width != e.W || dst.height != e.H || dst.format != TextureFormat.BC7)
        {
            // 游戏更新后图集重排过：位置全变了，宁可不换也不能贴花。
            return $"{name}: NOT applied, the game's atlas is {dst.width}x{dst.height} {dst.format}, the painted one {e.W}x{e.H} BC7";
        }
        if (e.Tex == null)
        {
            e.Tex = new Texture2D(e.W, e.H, TextureFormat.BC7, false, false) { name = "InfectedPlasmidia " + name, hideFlags = HideFlags.HideAndDontSave };
            e.Tex.LoadRawTextureData(e.Raw);
            e.Tex.Apply(false, true);
            e.Raw = null;
        }
        Graphics.CopyTexture(e.Tex, 0, 0, dst, 0, 0);
        return $"{name}: applied to '{dst.name}' ({dst.width}x{dst.height}, mips {dst.mipmapCount})";
    }
}