using System;
using System.IO;
using System.Threading;
using Robust.Client.Graphics;
using Robust.Shared.ContentPack;
using Robust.Shared.Graphics;
using Robust.Shared.IoC;
using Robust.Shared.Log;
using Robust.Shared.Maths;
using Robust.Shared.Utility;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.PixelFormats;
using YamlDotNet.RepresentationModel;

namespace Robust.Client.ResourceManagement
{
    public sealed class TextureResource : BaseResource, IBaseResource
    {
        private OwnedTexture _texture = default!;
        private bool _disposed;

        public override ResPath? Fallback => new("/Textures/noSprite.png");
        static bool IBaseResource.CanBeRemoved => true;

        public Texture Texture
        {
            get
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                return _texture;
            }
        }

        public override void Load(IDependencyCollection dependencies, ResPath path)
        {
            if (IsInRsi(path))
            {
                var sawmill = dependencies.Resolve<ILogManager>().GetSawmill("res");
                sawmill.Warning(
                    "Loading raw texture inside RSI: {Path}. Refer to the RSI state instead of the raw PNG.",
                    path);
            }

            var data = new LoadStepData {Path = path};

            LoadTextureParameters(dependencies.Resolve<IResourceManager>(), data);
            LoadPreTextureData(dependencies.Resolve<IResourceManager>(), data, SixLabors.ImageSharp.Configuration.Default);
            LoadTexture(dependencies.Resolve<IClyde>(), data);
            LoadFinish(dependencies.Resolve<IResourceCache>(), data);
        }

        private static bool IsInRsi(ResPath path)
        {
            var dir = path.Directory;
            if (dir == ResPath.Root)
                return false;

            return dir.Filename.EndsWith(".rsi");
        }

        internal static void LoadPreTextureData(IResourceManager cache, LoadStepData data, SixLabors.ImageSharp.Configuration configuration)
        {
            using (var stream = cache.ContentFileRead(data.Path))
            {
                data.Image = Image.Load<Rgba32>(new DecoderOptions { Configuration = configuration }, stream);
            }
        }

        internal static void LoadTextureParameters(IResourceManager cache, LoadStepData data)
        {
            data.LoadParameters = TryLoadTextureParameters(cache, data.Path) ?? TextureLoadParameters.Default;
        }

        internal static void LoadTexture(IClyde clyde, LoadStepData data)
        {
            data.Texture = clyde.LoadTextureFromImage(data.Image, data.Path.ToString(), data.LoadParameters);
        }

        internal void LoadFinish(IResourceCache cache, LoadStepData data)
        {
            _texture = data.Texture;

            if (cache is IResourceCacheInternal cacheInternal)
            {
                cacheInternal.TextureLoaded(new TextureLoadedEventArgs(data.Path, data.Image, this));
            }

            data.Image.Dispose();
        }

        /// <summary>
        /// Loads a texture from path as an <see cref="OwnedTexture"/>.
        /// Texture parameters are taken from a matching .yml file if present.
        /// </summary>
        public static OwnedTexture LoadOwnedTexture(IResourceManager resManager, IClyde clyde, ResPath path)
        {
            var loadParams = TryLoadTextureParameters(resManager, path) ?? TextureLoadParameters.Default;
            using var stream = resManager.ContentFileRead(path);
            using var image = Image.Load<Rgba32>(stream);
            return clyde.LoadTextureFromImage(image, path.ToString(), loadParams);
        }

        private static TextureLoadParameters? TryLoadTextureParameters(IResourceManager cache, ResPath path)
        {
            var metaPath = path.WithName(path.Filename + ".yml");
            if (cache.TryContentFileRead(metaPath, out var stream))
            {
                using (stream)
                {
                    YamlDocument yamlData;
                    using (var reader = new StreamReader(stream, EncodingHelpers.UTF8))
                    {
                        var yamlStream = new YamlStream();
                        yamlStream.Load(reader);
                        if (yamlStream.Documents.Count == 0)
                        {
                            return null;
                        }

                        yamlData = yamlStream.Documents[0];
                    }

                    return TextureLoadParameters.FromYaml((YamlMappingNode) yamlData.RootNode);
                }
            }

            return null;
        }

        public override void Reload(IDependencyCollection dependencies, ResPath path, CancellationToken ct = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            var data = new LoadStepData {Path = path};

            LoadTextureParameters(dependencies.Resolve<IResourceManager>(), data);
            LoadPreTextureData(dependencies.Resolve<IResourceManager>(), data, SixLabors.ImageSharp.Configuration.Default);

            if (data.Image.Width == _texture.Width && data.Image.Height == _texture.Height)
            {
                // Dimensions match, rewrite texture in place.
                _texture.SetSubImage(Vector2i.Zero, data.Image);
            }
            else
            {
                // Dimensions do not match, make new texture.
                _texture.Dispose();
                LoadTexture(dependencies.Resolve<IClyde>(), data);
                _texture = data.Texture;
            }

            data.Image.Dispose();
        }

        public override void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _texture?.Dispose();

            base.Dispose();
        }

        internal sealed class LoadStepData
        {
            public ResPath Path = default!;
            public Image<Rgba32> Image = default!;
            public TextureLoadParameters LoadParameters;
            public OwnedTexture Texture = default!;
            public bool Skip;
            public bool Bad;
        }

        // TODO: Due to a bug in Roslyn, NotNullIfNotNullAttribute doesn't work.
        // So this can't work with both nullables and non-nullables at the same time.
        // I decided to only have it work with non-nullables as such.
        public static implicit operator Texture(TextureResource res)
        {
            return res.Texture;
        }
    }
}
