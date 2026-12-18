using System.Reflection;
using System.Runtime.CompilerServices;
using Godot;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using GameMapPointType = MegaCrit.Sts2.Core.Map.MapPointType;

namespace RolltheSpire2.Ui.Icons;

internal static class NativeMapRoomIcons
{
    private static readonly ConditionalWeakTable<PackedScene, IconSource> Sources = new();
    private sealed record IconSource(SceneState State, ShaderMaterial Material);

    internal static ShaderMaterial CreateMaterial(PackedScene scene, Color paper)
    {
        // GetState and the Icon material belong to the shared native scene.
        // Disposing either wrapper invalidates it for other map views. Only
        // change the copy, preserving the donor's initial_color mask.
        var source = Sources.GetValue(scene, ReadSource);
        if (!GodotObject.IsInstanceValid(source.Material) || !ReferenceEquals(source.State, scene.GetState()))
        {
            Sources.Remove(scene);
            source = Sources.GetValue(scene, ReadSource);
        }
        var material = (ShaderMaterial)source.Material.Duplicate();
        material.SetShaderParameter("map_color", paper.Lerp(Colors.Gray, .5f));
        return material;
    }

    private static IconSource ReadSource(PackedScene scene)
    {
        var state = scene.GetState();
        for (int node = 0; node < state.GetNodeCount(); node++)
        {
            if (state.GetNodeName(node).ToString() != "Icon") continue;
            for (int prop = 0; prop < state.GetNodePropertyCount(node); prop++)
            {
                if (state.GetNodePropertyName(node, prop).ToString() != "material") continue;
                using var value = state.GetNodePropertyValue(node, prop);
                if (value.AsGodotObject() is ShaderMaterial material) return new(state, material);
            }
        }
        throw new InvalidOperationException("Vanilla map icon material unavailable");
    }

    // Both methods were private in 0.111 and became public in 0.113.
    private const BindingFlags NativeStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Func<GameMapPointType, string>? IconName = typeof(NNormalMapPoint)
        .GetMethod("IconName", NativeStatic, [typeof(GameMapPointType)])?.CreateDelegate<Func<GameMapPointType, string>>();
    private static readonly Func<string, string>? IconPath = typeof(NNormalMapPoint)
        .GetMethod("IconPath", NativeStatic, [typeof(string)])?.CreateDelegate<Func<string, string>>();

    internal static string PathFor(GameMapPointType type)
    {
        if (IconName is null || IconPath is null)
            throw new MissingMethodException(typeof(NNormalMapPoint).FullName, IconName is null ? "IconName" : "IconPath");
        return IconPath(IconName(type));
    }

    internal static Texture2D? Resolve(GameMapPointType type)
    {
        var path = PathFor(type);
        return ResourceLoader.Exists(path) ? ResourceLoader.Load<Texture2D>(path) : null;
    }

    internal static Texture2D? ResolveHistoryIcon(GameMapPointType point, MegaCrit.Sts2.Core.Rooms.RoomType room)
    {
        var path = MegaCrit.Sts2.Core.Helpers.ImageHelper.GetRoomIconPath(point, room, null);
        return path is not null && ResourceLoader.Exists(path) ? ResourceLoader.Load<Texture2D>(path) : null;
    }
}
