using Dalamud;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;

namespace RankSHelper;

internal sealed class CounterFont : IDisposable
{
    private readonly IUiBuilder ui;
    private readonly HashSet<char> requested = [];
    private FluentGlyphRangeBuilder glyphs;
    private volatile ushort[] ranges;
    private bool pending;

    internal IFontHandle Handle { get; }

    private CounterFont(IUiBuilder ui, FluentGlyphRangeBuilder glyphs)
    {
        this.ui = ui;
        this.glyphs = glyphs;
        ranges = glyphs.Build();
        // 仅在界面线程修改字符集合。卫月异步构建时读取完整的范围快照。
        Handle = ui.FontAtlas.NewDelegateFontHandle(step => step.OnPreBuild(toolkit =>
            toolkit.Font = toolkit.AddDalamudAssetFont(DalamudAsset.NotoSansCjkMedium, new SafeFontConfig
            {
                FontNo = 2, SizePx = ui.FontDefaultSizePx, GlyphRanges = ranges
            })));
    }

    internal static CounterFont Create(IUiBuilder ui, HuntCatalog catalog, IEnumerable<uint>? discardItems)
    {
        var glyphs = new FluentGlyphRangeBuilder().With(' ', '~')
            .With("寄了点我摇人锁定解线·—小异亚开始于预览鱼粉");
        foreach (var world in catalog.Worlds) glyphs.With(world.Name);
        foreach (var territory in HuntRules.CounterTerritories)
        {
            glyphs.With(catalog.ZoneName(territory));
            foreach (var id in HuntRules.Targets(territory))
                glyphs.With(CounterWidgets.TargetName(catalog, territory, id));
        }

        foreach (var item in discardItems ?? []) glyphs.With(catalog.ItemName(item));
        return new CounterFont(ui, glyphs);
    }

    // 湖区可手动舍弃任意物品。收集整行缺字，补齐前只让名称临时使用默认字体。
    internal unsafe IDisposable? ItemNameFallback(string name)
    {
        var font = ImGui.GetFont();
        var missing = false;
        foreach (var c in name)
        {
            if (font.FindGlyphNoFallback(c) != null) continue;
            missing = true;
            // 字体本身不支持的字也只尝试一次。
            if (char.IsSurrogate(c) || char.IsControl(c) || !requested.Add(c)) continue;
            glyphs.With(c);
            pending = true;
        }
        return missing ? ui.DefaultFontHandle.Push() : null;
    }

    internal void RebuildIfNeeded()
    {
        // 同一批物品合并为一次构建。前一批尚未完成时，保留新增字符到下一帧。
        if (!pending || !ui.FontAtlas.BuildTask.IsCompleted) return;
        ranges = glyphs.Build();
        pending = false;
        _ = RebuildAsync();
    }

    private async Task RebuildAsync()
    {
        try { await ui.FontAtlas.BuildFontsAsync().ConfigureAwait(false); }
        catch (Exception ex) { Services.Log.Warning(ex, "计数悬浮窗补充物品名字形失败"); }
    }

    public void Dispose() => Handle.Dispose();
}
