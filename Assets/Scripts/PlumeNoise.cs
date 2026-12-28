namespace VacuumPlumes
{
    using UnityEngine;

    /// <summary>A small tiling 3D noise texture for the lumps in the gas (two octaves of smooth value noise).</summary>
    public static class PlumeNoise
    {
        private const int Size = 32;

        public static Texture3D Make()
        {
            var random = new System.Random(1234);
            var coarse = Grid(8, random);
            var fine = Grid(16, random);
            var pixels = new Color32[Size * Size * Size];
            var min = float.MaxValue;
            var max = float.MinValue;
            var values = new float[pixels.Length];
            for (var z = 0; z < Size; z++)
            {
                for (var y = 0; y < Size; y++)
                {
                    for (var x = 0; x < Size; x++)
                    {
                        var u = new Vector3(x, y, z) / Size;
                        var value = Sample(coarse, 8, u) + (0.5f * Sample(fine, 16, u));
                        values[x + (Size * (y + (Size * z)))] = value;
                        min = Mathf.Min(min, value);
                        max = Mathf.Max(max, value);
                    }
                }
            }

            for (var i = 0; i < values.Length; i++)
            {
                var b = (byte)Mathf.RoundToInt(255f * (values[i] - min) / Mathf.Max(max - min, 1e-6f));
                pixels[i] = new Color32(b, b, b, 255);
            }

            var texture = new Texture3D(Size, Size, Size, TextureFormat.RGBA32, false)
            {
                name = "VacuumPlumes.Noise",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
            };
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            Object.DontDestroyOnLoad(texture);
            return texture;
        }

        /// <summary>For the turbulence (PlumeEddies): four different noises in its channels, so one look-up gives all four.</summary>
        public static Texture3D MakeEddies()
        {
            var pixels = new Color32[Size * Size * Size];
            for (var channel = 0; channel < 4; channel++)
            {
                var random = new System.Random(77 + (13 * channel));
                var coarse = Grid(6, random);
                var fine = Grid(12, random);
                var values = new float[pixels.Length];
                var min = float.MaxValue;
                var max = float.MinValue;
                for (var i = 0; i < values.Length; i++)
                {
                    var u = new Vector3(i % Size, i / Size % Size, i / (Size * Size)) / Size;
                    values[i] = Sample(coarse, 6, u) + (0.5f * Sample(fine, 12, u));
                    min = Mathf.Min(min, values[i]);
                    max = Mathf.Max(max, values[i]);
                }

                for (var i = 0; i < values.Length; i++)
                {
                    var pixel = pixels[i];
                    var b = (byte)Mathf.RoundToInt(255f * (values[i] - min) / Mathf.Max(max - min, 1e-6f));
                    pixels[i] = new Color32(channel == 0 ? b : pixel.r, channel == 1 ? b : pixel.g, channel == 2 ? b : pixel.b, channel == 3 ? b : pixel.a);
                }
            }

            var texture = new Texture3D(Size, Size, Size, TextureFormat.RGBA32, false)
            {
                name = "VacuumPlumes.Eddies",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
            };
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            Object.DontDestroyOnLoad(texture);
            return texture;
        }

        private static float[] Grid(int n, System.Random random)
        {
            var grid = new float[n * n * n];
            for (var i = 0; i < grid.Length; i++)
            {
                grid[i] = (float)random.NextDouble();
            }

            return grid;
        }

        /// <summary>Smoothly interpolated value noise on an n³ grid that wraps around.</summary>
        private static float Sample(float[] grid, int n, Vector3 u)
        {
            var p = u * n;
            int x0 = Mathf.FloorToInt(p.x), y0 = Mathf.FloorToInt(p.y), z0 = Mathf.FloorToInt(p.z);
            float fx = Smooth(p.x - x0), fy = Smooth(p.y - y0), fz = Smooth(p.z - z0);
            float At(int x, int y, int z) => grid[Wrap(x, n) + (n * (Wrap(y, n) + (n * Wrap(z, n))))];
            var a = Mathf.Lerp(Mathf.Lerp(At(x0, y0, z0), At(x0 + 1, y0, z0), fx), Mathf.Lerp(At(x0, y0 + 1, z0), At(x0 + 1, y0 + 1, z0), fx), fy);
            var b = Mathf.Lerp(Mathf.Lerp(At(x0, y0, z0 + 1), At(x0 + 1, y0, z0 + 1), fx), Mathf.Lerp(At(x0, y0 + 1, z0 + 1), At(x0 + 1, y0 + 1, z0 + 1), fx), fy);
            return Mathf.Lerp(a, b, fz);
        }

        private static float Smooth(float t) => t * t * (3f - (2f * t));

        private static int Wrap(int i, int n) => ((i % n) + n) % n;
    }
}
