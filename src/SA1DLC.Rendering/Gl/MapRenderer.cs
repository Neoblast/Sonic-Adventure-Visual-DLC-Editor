// SA1 DLC Editor - an editor for Sonic Adventure (Dreamcast) DLC.
// Author: Neoblast, for dreamcast.es (https://dreamcast.es).
//
// Built on the knowledge shared by the Sonic Adventure modding community and
// the SA Tools team (X-Hax) and its contributors. Thank you all.
// Licensed under the GNU General Public License v3.0 or later (see LICENSE).
// Not affiliated with SEGA. Sonic Adventure is a trademark of SEGA.
using System.Numerics;
using Silk.NET.OpenGL;
using SA1DLC.Formats.Textures;
using SA1DLC.Rendering.Camera;
using SA1DLC.Rendering.Scene;
namespace SA1DLC.Rendering.Gl;

public sealed class RenderOptions
{
    /// <summary>Cull back faces of materials that are not double sided. Off by default: SA1 winding varies between maps.</summary>
    public bool BackfaceCulling { get; set; }
    public bool Textured { get; set; } = true;
    /// <summary>Draw the sky of the map behind everything (when one was set with <see cref="MapRenderer.SetSky"/>).</summary>
    public bool ShowSky { get; set; } = true;
    /// <summary>Draw the game's own SET objects (read-only context) when a scene was set with <see cref="MapRenderer.SetGameObjects"/>.</summary>
    public bool ShowGameObjects { get; set; } = true;
    public Vector3 ClearColor { get; set; } = new(0.45f, 0.62f, 0.85f);
}

/// <summary>
/// Draws a <see cref="MapMesh"/> with OpenGL (3.3 core or OpenGL ES 3.0, which Avalonia uses through ANGLE on Windows).
/// All methods must be called on the thread that owns the GL context.
/// </summary>
public sealed class MapRenderer : IDisposable
{
    private sealed class GpuBatch
    {
        public uint Vao, Vbo;
        public int Count;
        public MeshBatch Source = null!;
    }

    private readonly GL _gl;
    private readonly uint _program;
    private readonly int _uMvp, _uTex, _uUseTex, _uAlpha, _uTint;
    private readonly List<GpuBatch> _batches = new();
    private readonly List<uint> _textures = new();
    private uint _white;
    private readonly List<GpuBatch> _dlcBatches = new();
    private readonly List<uint> _dlcTextures = new();
    private readonly List<GpuBatch> _skyBatches = new();
    private readonly List<uint> _skyTextures = new();
    private uint _quadVao, _quadVbo, _ovVao, _ovVbo;
    private sealed class GpuSetModel
    {
        public SetModel Model = null!;
        public readonly List<GpuBatch> Batches = new();
        public readonly List<uint> Textures = new();
    }
    private readonly Dictionary<string, GpuSetModel> _setModels = new();
    private SetScene? _setScene;
    private uint _setLineVao, _setLineVbo;
    private int _setLineVertices;
    /// <summary>Multiplier applied to the colour of SET objects so they read as context next to the DLC objects.</summary>
    public static readonly Vector3 SetObjectTint = new(0.82f, 0.88f, 1f);
    /// <summary>Number of SET instances drawn by the last <see cref="Render"/> call (after frustum and distance culling).</summary>
    public int LastSetInstancesDrawn { get; private set; }

    public MapRenderer(GL gl, bool isGles)
    {
        _gl = gl;
        string header = isGles ? "#version 300 es\nprecision highp float;\nprecision highp int;\n" : "#version 330 core\n";
        const string vs = @"
layout(location=0) in vec3 aPos;
layout(location=1) in vec2 aUv;
layout(location=2) in vec4 aCol;
uniform mat4 uMvp;
out vec2 vUv;
out vec4 vCol;
void main(){ vUv=aUv; vCol=aCol; gl_Position = uMvp * vec4(aPos,1.0); }";
        const string fs = @"
in vec2 vUv;
in vec4 vCol;
uniform sampler2D uTex;
uniform int uUseTex;
uniform int uAlpha;
uniform vec3 uTint;
out vec4 oColor;
void main(){
  vec4 c = vCol;
  if (uUseTex != 0) c *= texture(uTex, vUv);
  if (uAlpha != 0) { if (c.a < 0.04) discard; } else { c.a = 1.0; }
  c.rgb *= uTint;
  oColor = c;
}";
        _program = Link(header + vs, header + fs);
        _uMvp = gl.GetUniformLocation(_program, "uMvp");
        _uTex = gl.GetUniformLocation(_program, "uTex");
        _uUseTex = gl.GetUniformLocation(_program, "uUseTex");
        _uAlpha = gl.GetUniformLocation(_program, "uAlpha");
        _uTint = gl.GetUniformLocation(_program, "uTint");
        _white = UploadTexture(new byte[] { 255, 255, 255, 255 }, 1, 1);
        // Unit quad (two triangles, x and y from -0.5 to 0.5, v = 0 at the top) used for sprites.
        float[] q =
        {
            -0.5f, -0.5f, 0, 0, 1, 1, 1, 1, 1,   0.5f, -0.5f, 0, 1, 1, 1, 1, 1, 1,   0.5f, 0.5f, 0, 1, 0, 1, 1, 1, 1,
            -0.5f, -0.5f, 0, 0, 1, 1, 1, 1, 1,   0.5f, 0.5f, 0, 1, 0, 1, 1, 1, 1,   -0.5f, 0.5f, 0, 0, 0, 1, 1, 1, 1,
        };
        (_quadVao, _quadVbo) = CreateVertexBuffer(q, BufferUsageARB.StaticDraw);
        (_ovVao, _ovVbo) = CreateVertexBuffer(new float[MeshBatch.FloatsPerVertex], BufferUsageARB.DynamicDraw);
    }

    private (uint Vao, uint Vbo) CreateVertexBuffer(float[] data, BufferUsageARB usage)
    {
        uint vao = _gl.GenVertexArray(), vbo = _gl.GenBuffer();
        _gl.BindVertexArray(vao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, vbo);
        _gl.BufferData<float>(BufferTargetARB.ArrayBuffer, data, usage);
        uint stride = MeshBatch.FloatsPerVertex * sizeof(float);
        _gl.EnableVertexAttribArray(0);
        _gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, stride, 0);
        _gl.EnableVertexAttribArray(1);
        _gl.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, stride, 12);
        _gl.EnableVertexAttribArray(2);
        _gl.VertexAttribPointer(2, 4, VertexAttribPointerType.Float, false, stride, 20);
        _gl.BindVertexArray(0);
        return (vao, vbo);
    }

    private uint Link(string vsSrc, string fsSrc)
    {
        uint v = Compile(ShaderType.VertexShader, vsSrc), f = Compile(ShaderType.FragmentShader, fsSrc);
        uint prog = _gl.CreateProgram();
        _gl.AttachShader(prog, v);
        _gl.AttachShader(prog, f);
        _gl.LinkProgram(prog);
        _gl.GetProgram(prog, ProgramPropertyARB.LinkStatus, out int ok);
        if (ok == 0) throw new InvalidOperationException("Shader link failed: " + _gl.GetProgramInfoLog(prog));
        _gl.DeleteShader(v);
        _gl.DeleteShader(f);
        return prog;
    }

    private uint Compile(ShaderType type, string src)
    {
        uint s = _gl.CreateShader(type);
        _gl.ShaderSource(s, src);
        _gl.CompileShader(s);
        _gl.GetShader(s, ShaderParameterName.CompileStatus, out int ok);
        if (ok == 0) throw new InvalidOperationException($"{type} compile failed: {_gl.GetShaderInfoLog(s)}");
        return s;
    }

    private uint UploadTexture(byte[] rgba, int w, int h)
    {
        uint t = _gl.GenTexture();
        _gl.BindTexture(TextureTarget.Texture2D, t);
        _gl.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
        _gl.TexImage2D<byte>(TextureTarget.Texture2D, 0, InternalFormat.Rgba8, (uint)w, (uint)h, 0, PixelFormat.Rgba, PixelType.UnsignedByte, rgba);
        _gl.GenerateMipmap(TextureTarget.Texture2D);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.LinearMipmapLinear);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.Repeat);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.Repeat);
        return t;
    }

    private void UploadMesh(MapMesh mesh, PvmFile? textures, List<GpuBatch> batches, List<uint> textureList)
    {
        if (textures is not null)
            foreach (var t in textures.Textures)
                textureList.Add(t.Rgba is { Length: > 0 } && t.Width > 0 && t.Height > 0 && t.Rgba.Length == t.Width * t.Height * 4
                    ? UploadTexture(t.Rgba, t.Width, t.Height)
                    : UploadTexture(new byte[] { 255, 0, 255, 255 }, 1, 1));
        foreach (var b in mesh.Batches)
        {
            if (b.VertexCount == 0) continue;
            var (vao, vbo) = CreateVertexBuffer(b.Vertices, BufferUsageARB.StaticDraw);
            batches.Add(new GpuBatch { Source = b, Count = b.VertexCount, Vao = vao, Vbo = vbo });
        }
    }

    /// <summary>Replaces the current map. Pass null to clear.</summary>
    public void SetMap(MapMesh? mesh, PvmFile? textures)
    {
        ClearMap();
        if (mesh is null) return;
        UploadMesh(mesh, textures, _batches, _textures);
    }

    /// <summary>Replaces the sky (models drawn around the camera, behind the map). Pass null to remove it.</summary>
    public void SetSky(MapMesh? mesh, PvmFile? textures)
    {
        ClearBatches(_skyBatches, _skyTextures);
        if (mesh is null) return;
        UploadMesh(mesh, textures, _skyBatches, _skyTextures);
    }

    private void DrawSky(FlyCamera camera, float aspect, RenderOptions options)
    {
        // View without translation and a far plane that holds the whole dome; drawn without depth so the map always covers it.
        var view = camera.View;
        view.M41 = 0; view.M42 = 0; view.M43 = 0;
        var mvp = view * SA1DLC.Rendering.Camera.Projection.Perspective(camera.FovY, aspect, 1f, 1_000_000f);
        _gl.Disable(EnableCap.DepthTest);
        _gl.DepthMask(false);
        _gl.Disable(EnableCap.CullFace);
        _gl.UseProgram(_program);
        SetMvp(mvp);
        _gl.Uniform3(_uTint, 1f, 1f, 1f);
        _gl.Uniform1(_uTex, 0);
        _gl.ActiveTexture(TextureUnit.Texture0);
        for (int pass = 0; pass < 2; pass++)
        {
            if (pass == 1) { _gl.Enable(EnableCap.Blend); _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha); }
            else _gl.Disable(EnableCap.Blend);
            _gl.Uniform1(_uAlpha, pass);
            foreach (var b in _skyBatches)
            {
                if (b.Source.Alpha != (pass == 1)) continue;
                bool tex = options.Textured && b.Source.UseTexture;
                _gl.Uniform1(_uUseTex, tex ? 1 : 0);
                _gl.BindTexture(TextureTarget.Texture2D, tex && b.Source.TextureId >= 0 && b.Source.TextureId < _skyTextures.Count ? _skyTextures[b.Source.TextureId] : _white);
                _gl.BindVertexArray(b.Vao);
                _gl.DrawArrays(PrimitiveType.Triangles, 0, (uint)b.Count);
            }
        }
        _gl.Disable(EnableCap.Blend);
        _gl.DepthMask(true);
        _gl.Enable(EnableCap.DepthTest);
    }

    /// <summary>Replaces the DLC's own model and textures (used by model and sprite objects).</summary>
    public void SetDlcAssets(DlcSceneAssets? assets)
    {
        ClearBatches(_dlcBatches, _dlcTextures);
        if (assets is null) return;
        UploadMesh(assets.Model ?? new MapMesh(), assets.Textures, _dlcBatches, _dlcTextures);
    }

    /// <summary>Replaces the game's own objects (SET file) drawn as read-only context. Pass null to remove them.</summary>
    public void SetGameObjects(SetScene? scene)
    {
        ClearSetObjects();
        _setScene = scene;
        if (scene is null) return;
        foreach (var model in scene.Models.Values)
        {
            var gpu = new GpuSetModel { Model = model };
            UploadMesh(model.Mesh, model.Textures, gpu.Batches, gpu.Textures);
            _setModels[model.Key] = gpu;
        }
        if (scene.PlaceholderLines.Count >= MeshBatch.FloatsPerVertex)
        {
            (_setLineVao, _setLineVbo) = CreateVertexBuffer(scene.PlaceholderLines.ToArray(), BufferUsageARB.StaticDraw);
            _setLineVertices = scene.PlaceholderLines.Count / MeshBatch.FloatsPerVertex;
        }
    }

    private void ClearSetObjects()
    {
        foreach (var m in _setModels.Values) ClearBatches(m.Batches, m.Textures);
        _setModels.Clear();
        if (_setLineVao != 0) { _gl.DeleteVertexArray(_setLineVao); _gl.DeleteBuffer(_setLineVbo); _setLineVao = 0; _setLineVbo = 0; }
        _setLineVertices = 0;
        _setScene = null;
    }

    /// <summary>Draws the visible SET instances (opaque pass, then alpha pass) and the placeholder boxes. Not part of picking.</summary>
    private void DrawSetObjects(FlyCamera camera, Matrix4x4 viewProjection, RenderOptions options)
    {
        var scene = _setScene!;
        var visible = scene.Visible(new Frustum(viewProjection), camera.Position);
        LastSetInstancesDrawn = visible.Count;
        _gl.Uniform3(_uTint, SetObjectTint.X, SetObjectTint.Y, SetObjectTint.Z);
        for (int pass = 0; pass < 2; pass++)
        {
            bool alphaPass = pass == 1;
            if (alphaPass) { _gl.Enable(EnableCap.Blend); _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha); _gl.DepthMask(false); }
            else _gl.Disable(EnableCap.Blend);
            _gl.Uniform1(_uAlpha, alphaPass ? 1 : 0);
            foreach (int i in visible)
            {
                var inst = scene.Instances[i];
                if (!_setModels.TryGetValue(inst.ModelKey, out var gpu)) continue;
                SetMvp(inst.World * viewProjection);
                foreach (var b in gpu.Batches)
                {
                    if (b.Source.Alpha != alphaPass) continue;
                    bool tex = options.Textured && b.Source.UseTexture;
                    _gl.Uniform1(_uUseTex, tex ? 1 : 0);
                    _gl.BindTexture(TextureTarget.Texture2D, tex && b.Source.TextureId >= 0 && b.Source.TextureId < gpu.Textures.Count ? gpu.Textures[b.Source.TextureId] : _white);
                    if (options.BackfaceCulling && !b.Source.DoubleSided) { _gl.Enable(EnableCap.CullFace); _gl.CullFace(TriangleFace.Back); }
                    else _gl.Disable(EnableCap.CullFace);
                    _gl.BindVertexArray(b.Vao);
                    _gl.DrawArrays(PrimitiveType.Triangles, 0, (uint)b.Count);
                }
            }
        }
        _gl.DepthMask(true);
        _gl.Disable(EnableCap.CullFace);
        _gl.Uniform3(_uTint, 1f, 1f, 1f);
        if (_setLineVertices > 0)
        {
            SetMvp(viewProjection);
            _gl.Uniform1(_uUseTex, 0);
            _gl.Uniform1(_uAlpha, 1);
            _gl.BindTexture(TextureTarget.Texture2D, _white);
            _gl.Enable(EnableCap.Blend);
            _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
            _gl.BindVertexArray(_setLineVao);
            _gl.DrawArrays(PrimitiveType.Lines, 0, (uint)_setLineVertices);
        }
        _gl.Disable(EnableCap.Blend);
    }

    private void ClearBatches(List<GpuBatch> batches, List<uint> textures)
    {
        foreach (var b in batches) { _gl.DeleteVertexArray(b.Vao); _gl.DeleteBuffer(b.Vbo); }
        batches.Clear();
        foreach (var t in textures) _gl.DeleteTexture(t);
        textures.Clear();
    }
    private void ClearMap() => ClearBatches(_batches, _textures);

    /// <summary>Draws into the framebuffer currently bound. <paramref name="width"/>/<paramref name="height"/> are in pixels.</summary>
    public void Render(FlyCamera camera, int width, int height, RenderOptions options, SceneFrame? frame = null)
    {
        _gl.Viewport(0, 0, (uint)width, (uint)height);
        _gl.ClearColor(options.ClearColor.X, options.ClearColor.Y, options.ClearColor.Z, 1f);
        _gl.DepthMask(true);
        _gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
        if (options.ShowSky && _skyBatches.Count > 0) DrawSky(camera, width / (float)Math.Max(1, height), options);
        if (_batches.Count == 0 && frame is null) return;
        _gl.Enable(EnableCap.DepthTest);
        _gl.DepthFunc(DepthFunction.Lequal);
        // The right-handed projection mirrors screen-space winding compared with the old left-handed one, so the front face is Cw.
        _gl.FrontFace(FrontFaceDirection.CW);
        _gl.UseProgram(_program);
        var mvp = camera.ViewProjection(width / (float)Math.Max(1, height));
        unsafe
        {
            _gl.UniformMatrix4(_uMvp, 1, false, (float*)&mvp);
        }
        var viewProjection = mvp;
        _gl.Uniform1(_uTex, 0);
        _gl.Uniform3(_uTint, 1f, 1f, 1f);
        _gl.ActiveTexture(TextureUnit.Texture0);
        for (int pass = 0; pass < 2; pass++)
        {
            bool alphaPass = pass == 1;
            if (alphaPass)
            {
                _gl.Enable(EnableCap.Blend);
                _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
                _gl.DepthMask(false);
            }
            else _gl.Disable(EnableCap.Blend);
            _gl.Uniform1(_uAlpha, alphaPass ? 1 : 0);
            foreach (var b in _batches)
            {
                if (b.Source.Alpha != alphaPass) continue;
                bool tex = options.Textured && b.Source.UseTexture;
                _gl.Uniform1(_uUseTex, tex ? 1 : 0);
                _gl.BindTexture(TextureTarget.Texture2D, tex && b.Source.TextureId >= 0 && b.Source.TextureId < _textures.Count ? _textures[b.Source.TextureId] : _white);
                if (options.BackfaceCulling && !b.Source.DoubleSided) { _gl.Enable(EnableCap.CullFace); _gl.CullFace(TriangleFace.Back); }
                else _gl.Disable(EnableCap.CullFace);
                _gl.BindVertexArray(b.Vao);
                _gl.DrawArrays(PrimitiveType.Triangles, 0, (uint)b.Count);
            }
        }
        _gl.DepthMask(true);
        _gl.Disable(EnableCap.Blend);
        LastSetInstancesDrawn = 0;
        if (_setScene is not null && options.ShowGameObjects) DrawSetObjects(camera, viewProjection, options);
        if (frame is not null) DrawFrame(frame, viewProjection, options);
        _gl.BindVertexArray(0);
    }

    private void SetMvp(Matrix4x4 m)
    {
        unsafe { _gl.UniformMatrix4(_uMvp, 1, false, (float*)&m); }
    }

    private uint DlcTexture(int i) => i >= 0 && i < _dlcTextures.Count ? _dlcTextures[i] : _white;

    private void DrawOverlay(List<float> verts, PrimitiveType type)
    {
        if (verts.Count < MeshBatch.FloatsPerVertex) return;
        _gl.BindVertexArray(_ovVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _ovVbo);
        _gl.BufferData<float>(BufferTargetARB.ArrayBuffer, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(verts), BufferUsageARB.DynamicDraw);
        _gl.DrawArrays(type, 0, (uint)(verts.Count / MeshBatch.FloatsPerVertex));
    }

    /// <summary>Draws DLC instances, then depth-tested lines, then the always-on-top gizmo geometry.</summary>
    private void DrawFrame(SceneFrame frame, Matrix4x4 viewProjection, RenderOptions options)
    {
        _gl.UseProgram(_program);
        _gl.Uniform1(_uTex, 0);
        _gl.ActiveTexture(TextureUnit.Texture0);
        _gl.Enable(EnableCap.DepthTest);
        _gl.Disable(EnableCap.CullFace);
        foreach (var obj in frame.Objects)
        {
            SetMvp(obj.World * viewProjection);
            if (obj.Kind == SceneObjectKind.Sprite)
            {
                _gl.Enable(EnableCap.Blend);
                _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
                _gl.Uniform1(_uAlpha, 1);
                bool has = obj.TextureIndex >= 0 && obj.TextureIndex < _dlcTextures.Count && options.Textured;
                _gl.Uniform1(_uUseTex, has ? 1 : 0);
                _gl.BindTexture(TextureTarget.Texture2D, has ? _dlcTextures[obj.TextureIndex] : _white);
                _gl.BindVertexArray(_quadVao);
                _gl.DrawArrays(PrimitiveType.Triangles, 0, 6);
                _gl.Disable(EnableCap.Blend);
                continue;
            }
            for (int pass = 0; pass < 2; pass++)
            {
                bool alphaPass = pass == 1;
                if (alphaPass) { _gl.Enable(EnableCap.Blend); _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha); _gl.DepthMask(false); }
                _gl.Uniform1(_uAlpha, alphaPass ? 1 : 0);
                foreach (var b in _dlcBatches)
                {
                    if (b.Source.Alpha != alphaPass) continue;
                    bool tex = options.Textured && b.Source.UseTexture;
                    _gl.Uniform1(_uUseTex, tex ? 1 : 0);
                    _gl.BindTexture(TextureTarget.Texture2D, tex ? DlcTexture(DlcSceneBuilder.TextureFor(obj, b.Source)) : _white);
                    _gl.BindVertexArray(b.Vao);
                    _gl.DrawArrays(PrimitiveType.Triangles, 0, (uint)b.Count);
                }
                if (alphaPass) { _gl.DepthMask(true); _gl.Disable(EnableCap.Blend); }
            }
        }
        SetMvp(viewProjection);
        _gl.Uniform1(_uUseTex, 0);
        _gl.Uniform1(_uAlpha, 1);
        _gl.BindTexture(TextureTarget.Texture2D, _white);
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        DrawOverlay(frame.DepthLines, PrimitiveType.Lines);
        _gl.Disable(EnableCap.DepthTest);
        DrawOverlay(frame.TopTriangles, PrimitiveType.Triangles);
        DrawOverlay(frame.TopLines, PrimitiveType.Lines);
        _gl.Enable(EnableCap.DepthTest);
        _gl.Disable(EnableCap.Blend);
    }
    /// <summary>
    /// Renders into an off-screen framebuffer of a fixed size and returns RGBA pixels (row 0 at the top).
    /// The framebuffer that was bound before (<paramref name="restoreFramebuffer"/>) is bound again afterwards.
    /// </summary>
    public byte[] RenderToImage(FlyCamera camera, int width, int height, RenderOptions options, int restoreFramebuffer, SceneFrame? frame = null)
    {
        uint fbo = _gl.GenFramebuffer(), color = _gl.GenRenderbuffer(), depth = _gl.GenRenderbuffer();
        try
        {
            _gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, color);
            _gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer, InternalFormat.Rgba8, (uint)width, (uint)height);
            _gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, depth);
            _gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer, InternalFormat.DepthComponent24, (uint)width, (uint)height);
            _gl.BindFramebuffer(FramebufferTarget.Framebuffer, fbo);
            _gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, RenderbufferTarget.Renderbuffer, color);
            _gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, RenderbufferTarget.Renderbuffer, depth);
            var status = _gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
            if (status != GLEnum.FramebufferComplete) throw new InvalidOperationException($"Off-screen framebuffer incomplete: {status}");
            Render(camera, width, height, options, frame);
            var px = new byte[width * height * 4];
            _gl.PixelStore(PixelStoreParameter.PackAlignment, 1);
            _gl.ReadPixels<byte>(0, 0, (uint)width, (uint)height, PixelFormat.Rgba, PixelType.UnsignedByte, px);
            var flipped = new byte[px.Length];
            int row = width * 4;
            for (int y = 0; y < height; y++) System.Buffer.BlockCopy(px, (height - 1 - y) * row, flipped, y * row, row);
            return flipped;
        }
        finally
        {
            _gl.BindFramebuffer(FramebufferTarget.Framebuffer, (uint)restoreFramebuffer);
            _gl.DeleteFramebuffer(fbo);
            _gl.DeleteRenderbuffer(color);
            _gl.DeleteRenderbuffer(depth);
        }
    }

    public void Dispose()
    {
        ClearMap(); ClearSetObjects(); ClearBatches(_skyBatches, _skyTextures);
        ClearBatches(_dlcBatches, _dlcTextures);
        _gl.DeleteVertexArray(_quadVao); _gl.DeleteBuffer(_quadVbo); _gl.DeleteVertexArray(_ovVao); _gl.DeleteBuffer(_ovVbo);
        _gl.DeleteTexture(_white);
        _gl.DeleteProgram(_program);
    }
}

