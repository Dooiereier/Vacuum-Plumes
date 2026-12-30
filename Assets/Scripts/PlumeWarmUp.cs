namespace VacuumPlumes
{
    using System.Collections.Generic;
    using UnityEngine;
    using UnityEngine.Rendering;

    /// <summary>
    /// The graphics driver prepares each version of a shader the first time something is drawn with it, which can freeze the
    /// game for seconds (macOS keeps the result until the shader changes). So every version is drawn once beforehand, with
    /// triangles without any area: those that fill the small textures while the game starts, those in the scene
    /// in the first frame of a flight, as they depend on the game's own cameras.
    /// </summary>
    public static class PlumeWarmUp
    {
        private static readonly string[] Keywords = { "PLUME_EDDIES", "PLUME_WALL" };
        private static readonly HashSet<string> Ready = new HashSet<string>();
        private static readonly Dictionary<Camera, CommandBuffer> Waiting = new Dictionary<Camera, CommandBuffer>();
        private static readonly HashSet<Camera> Seen = new HashSet<Camera>();
        private static Mesh _pieces;
        private static Mesh _points;
        private static Mesh _box;

        /// <summary>While the game starts: all that is drawn into the small textures.</summary>
        public static void Fill()
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            RenderTexture low = null, front = null, plain = null, away = null;
            var active = RenderTexture.active;
            var commands = new CommandBuffer { name = "VacuumPlumes.WarmUp" };
            try
            {
                low = Make(16);
                front = Make(0);
                plain = Make(0);
                away = Make(0);
                var draws = 0;
                for (var version = 0; version < 1 << Keywords.Length; version++)
                {
                    for (var i = 0; i < Keywords.Length; i++)
                    {
                        if ((version & (1 << i)) != 0)
                        {
                            commands.EnableShaderKeyword(Keywords[i]);
                        }
                        else
                        {
                            commands.DisableShaderKeyword(Keywords[i]);
                        }
                    }

                    commands.SetRenderTarget(low);
                    draws += Draw(commands, Pieces(), PlumeShader.Material, PlumeLowRes.FillNear, PlumeLowRes.FillInside);
                    if (version == 0)
                    {
                        draws += Draw(commands, Pieces(), PlumeShader.Material, 0, 1);
                    }

                    commands.SetRenderTarget(new RenderTargetIdentifier[] { low, front }, low);
                    draws += Draw(commands, Pieces(), PlumeLowRes.WithCraft(PlumeShader.Material, false), PlumeLowRes.FillBothNear, PlumeLowRes.FillBothInside);
                    draws += Draw(commands, Pieces(), PlumeLowRes.WithCraft(PlumeShader.Material, true), PlumeLowRes.FillBothNear, PlumeLowRes.FillBothInside);
                }

                foreach (var keyword in Keywords)
                {
                    commands.DisableShaderKeyword(keyword);
                }

                if (PlumeFire.Available)
                {
                    commands.SetRenderTarget(new RenderTargetIdentifier[] { plain, away }, plain);
                    draws += Draw(commands, Box(), PlumeFire.SharedMaterial(false), 0);
                    draws += Draw(commands, Box(), PlumeFire.SharedMaterial(true), 0);
                }

                Graphics.ExecuteCommandBuffer(commands);
                Finish(low);
                PlumeLog.Info($"Prepared {draws} drawing steps in {watch.ElapsedMilliseconds} ms.");
            }
            catch (System.Exception e)
            {
                // Only a head start: they are prepared when first drawn.
                PlumeLog.Warning($"Couldn't prepare the shaders beforehand: {e.Message}");
            }
            finally
            {
                RenderTexture.active = active;
                commands.Release();
                Drop(low);
                Drop(front);
                Drop(plain);
                Drop(away);
            }
        }

        /// <summary>Before a camera that shows the plumes draws: what is drawn in the scene itself, once for each such camera's kind of picture.</summary>
        public static void BeforeCamera(Camera camera)
        {
            if (!Seen.Add(camera))
            {
                return;
            }

            var target = camera.targetTexture;
            var kind = $"{camera.name} {camera.allowHDR} {camera.allowMSAA} {QualitySettings.antiAliasing} {camera.actualRenderingPath} {(target != null ? $"{target.graphicsFormat} {target.antiAliasing}" : "screen")}";
            if (!Ready.Add(kind))
            {
                return;
            }

            var commands = new CommandBuffer { name = "VacuumPlumes.WarmUp" };
            Draw(commands, Pieces(), PlumeShader.Material, 0, 1);
            Draw(commands, Pieces(), PlumeLowRes.WithCraft(PlumeShader.Material, false), 0, 1);
            Draw(commands, Pieces(), PlumeLowRes.WithCraft(PlumeShader.Material, true), 0, 1);
            Draw(commands, Points(), PlumeShader.Material, 0, 1);
            if (PlumeFire.Available)
            {
                Draw(commands, Box(), PlumeFire.SharedMaterial(false), 1);
                Draw(commands, Box(), PlumeFire.SharedMaterial(true), 1);
            }

            camera.AddCommandBuffer(CameraEvent.AfterForwardAlpha, commands);
            Waiting[camera] = commands;
        }

        /// <summary>After it has drawn: once is enough.</summary>
        public static void AfterCamera(Camera camera)
        {
            if (Waiting.Count > 0 && Waiting.TryGetValue(camera, out var commands))
            {
                camera.RemoveCommandBuffer(CameraEvent.AfterForwardAlpha, commands);
                commands.Release();
                Waiting.Remove(camera);
            }
        }

        /// <summary>The flight ends: a camera that never got to draw is gone or stays as it was.</summary>
        public static void Clear()
        {
            foreach (var pair in Waiting)
            {
                if (pair.Key != null)
                {
                    pair.Key.RemoveCommandBuffer(CameraEvent.AfterForwardAlpha, pair.Value);
                }

                pair.Value.Release();
            }

            Waiting.Clear();
            Seen.Clear();
        }

        private static int Draw(CommandBuffer commands, Mesh mesh, Material material, params int[] passes)
        {
            foreach (var pass in passes)
            {
                commands.DrawMesh(mesh, Matrix4x4.identity, material, 0, pass);
            }

            return passes.Length;
        }

        /// <summary>The driver may work behind the game's back: wait until it is done, so it doesn't hold up the first flight.</summary>
        private static void Finish(RenderTexture texture)
        {
            var pixel = new Texture2D(1, 1, TextureFormat.RGBAHalf, false, true);
            RenderTexture.active = texture;
            pixel.ReadPixels(new Rect(0f, 0f, 1f, 1f), 0, 0, false);
            Object.Destroy(pixel);
        }

        // The same kinds of corners as the real meshes: the driver prepares a version for each.
        private static Mesh Pieces()
        {
            if (_pieces == null)
            {
                _pieces = Flat("VacuumPlumes.WarmPieces");
                _pieces.SetUVs(0, new List<Vector4>(new Vector4[3]));
            }

            return _pieces;
        }

        private static Mesh Points()
        {
            if (_points == null)
            {
                _points = Flat("VacuumPlumes.WarmPoints");
                _points.SetUVs(0, new List<Vector4>(new Vector4[3]));
                _points.SetUVs(1, new List<Vector4>(new Vector4[3]));
            }

            return _points;
        }

        private static Mesh Box()
        {
            _box = _box != null ? _box : Flat("VacuumPlumes.WarmBox");
            return _box;
        }

        private static Mesh Flat(string name) => new Mesh { name = name, vertices = new Vector3[3], triangles = new[] { 0, 1, 2 } };

        private static RenderTexture Make(int depth)
        {
            var texture = new RenderTexture(8, 8, depth, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            texture.Create();
            return texture;
        }

        private static void Drop(RenderTexture texture)
        {
            if (texture != null)
            {
                texture.Release();
                Object.Destroy(texture);
            }
        }
    }
}
