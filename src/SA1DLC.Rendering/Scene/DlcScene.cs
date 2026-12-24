// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Numerics;
using SA1DLC.Core.Dlc;
using SA1DLC.Formats.IO;
using SA1DLC.Formats.Models;
using SA1DLC.Formats.Textures;
using SA1DLC.Rendering.Picking;
namespace SA1DLC.Rendering.Scene;

/// <summary>The model and textures embedded in a DLC, ready to draw and pick.</summary>
public sealed class DlcSceneAssets
{
    public MapMesh? Model { get; init; }
    public PvmFile? Textures { get; init; }
    /// <summary>Local-space triangles of <see cref="Model"/> for picking.</summary>
    public Vector3[]? ModelTriangles { get; init; }
    public List<string> Warnings { get; } = new();
    public static DlcSceneAssets Empty { get; } = new();

    /// <summary>Decodes the embedded PRS model and PVM textures. Problems become warnings; the result is always usable.</summary>
    public static DlcSceneAssets Load(DlcFile dlc)
    {
        var warnings = new List<string>();
        MapMesh? model = null;
        PvmFile? pvm = null;
        if (dlc.ModelData.Length > 0)
        {
            try
            {
                var (buffer, offset) = dlc.DecompressModel();
                var obj = NjObject.Read(new DataReader(buffer, DlcFile.ModelBaseKey), offset);
                model = MapMeshBuilder.BuildFromObject(obj);
                if (model.TriangleCount == 0) { warnings.Add("The DLC model has no triangles."); model = null; }
            }
            catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or IndexOutOfRangeException or ArgumentException)
            {
                warnings.Add("DLC model: " + ex.Message);
            }
        }
        if (dlc.TextureData.Length > 0)
        {
            try { pvm = PvmFile.Parse(dlc.TextureData); }
            catch (Exception ex) when (ex is InvalidDataException or ArgumentException or IndexOutOfRangeException) { warnings.Add("DLC textures: " + ex.Message); }
        }
        var assets = new DlcSceneAssets { Model = model, Textures = pvm, ModelTriangles = model is null ? null : MeshRaycaster.Triangles(model) };
        assets.Warnings.AddRange(warnings);
        return assets;
    }
}

/// <summary>How a DLC record maps to the world (units, rotation, preview animation).</summary>
public static class DlcPlacement
{
    /// <summary>Scale bytes are tenths: 10 is 1.0 (the original editor's documented behaviour).</summary>
    public const float ScaleDivisor = 10f;
    /// <summary>Edge length of a sprite at scale 1.0.</summary>
    public const float SpriteBaseSize = 20f;
    /// <summary>
    /// Preview only: BAMS added per frame (at 60 fps) for each unit of RotSpeed. The real in-game factor is not documented,
    /// so this is an approximation that keeps "higher is faster".
    /// </summary>
    public const float RotSpeedBamsPerFrame = 64f;
    public const float MinTriggerHalfExtent = 2f;

    public static float Bams(double value) => DlcRotation.BamsToRadians(value);

    public static Vector3 Position(DlcObject o) => new(o.X, o.Y, o.Z);

    public static Vector3 Scale(DlcObject o) => new(o.ScaleX / ScaleDivisor, o.ScaleY / ScaleDivisor, o.ScaleZ / ScaleDivisor);

    /// <summary>Rotation of the object at <paramref name="seconds"/> of preview time (initial rotation plus RotSpeed animation).</summary>
    public static (float X, float Y, float Z) Rotation(DlcObject o, float seconds)
    {
        double k = RotSpeedBamsPerFrame * 60.0 * seconds;
        return (Bams(o.RotationX + o.RotSpeedX * k), Bams(o.RotationY + o.RotSpeedY * k), Bams(o.RotationZ + o.RotSpeedZ * k));
    }

    /// <summary>Model matrix (row-vector convention): scale, rotate X then Y then Z, translate.</summary>
    public static Matrix4x4 ModelMatrix(DlcObject o, float seconds)
    {
        var (rx, ry, rz) = Rotation(o, seconds);
        return Matrix4x4.CreateScale(Scale(o)) * DlcRotation.Matrix(rx, ry, rz) * Matrix4x4.CreateTranslation(Position(o));
    }

    /// <summary>Half extents of the wire box that stands for an invisible trigger.</summary>
    public static Vector3 TriggerHalfExtent(DlcObject o) => new(MathF.Max(MinTriggerHalfExtent, o.TriggerDistance));

    /// <summary>
    /// Matrix of the unit quad (x,y in -0.5..0.5, facing local +Z) placed with the record's rotation, in the same order as
    /// <see cref="ModelMatrix"/>. Sprites do not turn toward the camera: the samples (Hallow.VMS) store a different heading per
    /// sprite, and lying-flat sprites (RotationX 0xC000), and no flag marks a billboard.
    /// <paramref name="aspect"/> is the texture's width / height.
    /// </summary>
    public static Matrix4x4 SpriteMatrix(DlcObject o, float aspect, float seconds)
    {
        var (rx, ry, rz) = Rotation(o, seconds);
        var s = Scale(o);
        var size = new Vector3(SpriteBaseSize * s.X * aspect, SpriteBaseSize * s.Y, 1f);
        return Matrix4x4.CreateScale(size) * DlcRotation.Matrix(rx, ry, rz) * Matrix4x4.CreateTranslation(Position(o));
    }
}

/// <summary>Turns DLC records into draw instances, overlays and pick targets.</summary>
public static class DlcSceneBuilder
{
    private static readonly Vector4 BoxColor = new(0.2f, 0.9f, 1f, 0.9f);
    private static readonly Vector4 SelectedColor = new(1f, 0.9f, 0.1f, 1f);
    private static readonly Vector4 MissingColor = new(1f, 0.2f, 1f, 0.9f);

    private static readonly Vector3 QuadMin = new(-0.5f, -0.5f, -0.01f), QuadMax = new(0.5f, 0.5f, 0.01f);

    private static float SpriteAspect(DlcObject o, DlcSceneAssets assets)
    {
        if (assets.Textures is { } pvm && o.Texture < pvm.Textures.Count && pvm.Textures[o.Texture] is { Width: > 0, Height: > 0 } t)
            return (float)t.Width / t.Height;
        return 1f;
    }

    /// <summary>The local box, world matrix and optional triangles that describe one object.</summary>
    public static PickTarget CreateTarget(DlcObject o, DlcSceneAssets assets, float seconds)
    {
        switch ((DlcObjectType)o.ObjectType)
        {
            case DlcObjectType.Model when assets.Model is { } model:
                return new PickTarget(o, DlcPlacement.ModelMatrix(o, seconds), model.Min, model.Max, assets.ModelTriangles);
            case DlcObjectType.Sprite:
                return new PickTarget(o, DlcPlacement.SpriteMatrix(o, SpriteAspect(o, assets), seconds), QuadMin, QuadMax);
            case DlcObjectType.Invisible:
            {
                var h = DlcPlacement.TriggerHalfExtent(o);
                return new PickTarget(o, Matrix4x4.CreateTranslation(DlcPlacement.Position(o)), -h, h);
            }
            default:
            {
                // Model without a usable DLC model, or an unknown type byte: a small placeholder box so it stays visible and selectable.
                var h = new Vector3(8f);
                return new PickTarget(o, Matrix4x4.CreateTranslation(DlcPlacement.Position(o)), -h, h);
            }
        }
    }

    /// <summary>
    /// Texture slot in the DLC PVM for one draw: a sprite uses the record's Texture byte; a model batch uses its own material
    /// texture id, so a model keeps all its textures (the Texture byte does not apply to models).
    /// </summary>
    public static int TextureFor(SceneObject obj, MeshBatch? batch) =>
        obj.Kind == SceneObjectKind.Model && batch is not null ? batch.TextureId : obj.TextureIndex;

    public static List<PickTarget> CreateTargets(IEnumerable<DlcObject> objects, DlcSceneAssets assets, float seconds) =>
        objects.Select(o => CreateTarget(o, assets, seconds)).ToList();

    public static SceneFrame BuildFrame(IEnumerable<DlcObject> objects, DlcObject? selected, DlcSceneAssets assets, float seconds, Gizmo? gizmo)
    {
        var frame = new SceneFrame();
        foreach (var o in objects)
        {
            var type = (DlcObjectType)o.ObjectType;
            var target = CreateTarget(o, assets, seconds);
            if (type == DlcObjectType.Model && assets.Model is not null)
                frame.Objects.Add(new SceneObject { Kind = SceneObjectKind.Model, World = target.World, TextureIndex = o.Texture });
            else if (type == DlcObjectType.Sprite)
                frame.Objects.Add(new SceneObject { Kind = SceneObjectKind.Sprite, World = target.World, TextureIndex = o.Texture });
            else
                Overlay.WireBox(frame.DepthLines, target.World, target.LocalMin, target.LocalMax, type == DlcObjectType.Invisible ? BoxColor : MissingColor);
            if (ReferenceEquals(o, selected))
                Overlay.WireBox(frame.DepthLines, target.World, target.LocalMin, target.LocalMax, SelectedColor);
        }
        gizmo?.Build(frame.TopLines, frame.TopTriangles);
        return frame;
    }
}
