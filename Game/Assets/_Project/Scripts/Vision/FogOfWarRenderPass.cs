using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace LastStand.Vision
{
    /// <summary>
    /// Полноэкранный проход тумана войны (Render Graph): восстанавливает мировую XZ по глубине
    /// и затемняет цвет кадра по текстуре тумана. Ставится в очередь из <see cref="FogOfWar"/>
    /// только для игровой камеры, без правки ассетов рендерера.
    /// </summary>
    internal sealed class FogOfWarRenderPass : ScriptableRenderPass
    {
        private const string PassName = "LastStand Fog Of War";
        private const string ColorTextureName = "_LS_FogColor";

        private readonly Material material;

        private sealed class PassData
        {
            internal Material material;
            internal TextureHandle source;
        }

        public FogOfWarRenderPass(Material material)
        {
            this.material = material;
            renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing;
            // Проход читает цвет кадра — нужен промежуточный буфер, не back buffer.
            requiresIntermediateTexture = true;
            ConfigureInput(ScriptableRenderPassInput.Depth);
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (material == null)
                return;

            UniversalResourceData resources = frameData.Get<UniversalResourceData>();
            if (resources.isActiveTargetBackBuffer)
                return;

            TextureHandle source = resources.activeColorTexture;
            TextureHandle depth = resources.cameraDepthTexture;
            if (!source.IsValid() || !depth.IsValid())
                return;

            TextureDesc desc = renderGraph.GetTextureDesc(source);
            desc.name = ColorTextureName;
            desc.clearBuffer = false;
            TextureHandle destination = renderGraph.CreateTexture(desc);

            using (IRasterRenderGraphBuilder builder = renderGraph.AddRasterRenderPass<PassData>(PassName, out PassData data))
            {
                data.material = material;
                data.source = source;
                builder.UseTexture(source, AccessFlags.Read);
                builder.UseTexture(depth, AccessFlags.Read);
                builder.SetRenderAttachment(destination, 0, AccessFlags.Write);
                builder.SetRenderFunc(static (PassData d, RasterGraphContext context) =>
                {
                    RTHandle src = d.source;
                    Blitter.BlitTexture(context.cmd, src, new Vector4(1f, 1f, 0f, 0f), d.material, 0);
                });
            }

            // Следующие проходы (пост-обработка) берут уже затемнённый кадр.
            resources.cameraColor = destination;
        }
    }
}
