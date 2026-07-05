// OsmToJson - 将 OSM PBF 行政区划数据转换为控制台树形展示
// 依赖: OsmSharp (NuGet)
// 用法: dotnet run  (硬编码了 PBF 路径, 改下面 inputPath 即可)

using OsmSharp;
using OsmSharp.Streams;

// ===== 配置 =====
// 要读取的 PBF 文件路径，改成你自己的即可
string inputPath = @"C:\Users\lushu\Downloads\vietnam-260704.osm.pbf";
// 只提取 admin_level 2~8 的数据（2=国家, 4=省, 6=县, 8=乡镇）
int minLevel = 2, maxLevel = 8;

Console.Error.WriteLine($"Reading {inputPath} ...");

// ===== 第一步：读取 PBF，收集所有行政区划 Relation =====
using var fileStream = File.OpenRead(inputPath);
var source = new PBFOsmStreamSource(fileStream);

// 存储所有行政区划
var regions = new List<OsmRegion>();
// 存储父子关系链接 (parentId, childId)
var childLinks = new List<(long ParentId, long ChildId)>();

foreach (var obj in source)
{
    // 只处理 Relation（行政边界都是 Relation）
    if (obj.Type != OsmGeoType.Relation) continue;
    var rel = (Relation)obj;

    // 过滤：必须为行政边界
    if (!rel.Tags.TryGetValue("boundary", out var bv) || bv != "administrative")
        continue;

    // 过滤：必须有 admin_level
    if (!rel.Tags.TryGetValue("admin_level", out var levelStr) ||
        !int.TryParse(levelStr, out var level))
        continue;

    // 过滤：只取指定层级范围
    if (level < minLevel || level > maxLevel) continue;

    // 过滤：必须有名称
    rel.Tags.TryGetValue("name", out var name);
    if (string.IsNullOrEmpty(name)) continue;

    rel.Tags.TryGetValue("name:en", out var nameEn);
    rel.Tags.TryGetValue("ISO3166-1", out var iso);
    rel.Tags.TryGetValue("ISO3166-2", out var iso2);

    // 收集子区域链接（OSM 约定：Relation 的 subarea member = 下级区域）
    if (rel.Members != null)
    {
        foreach (var member in rel.Members)
        {
            if (member.Type == OsmGeoType.Relation && member.Role == "subarea")
                childLinks.Add((rel.Id!.Value, member.Id));
        }
    }

    regions.Add(new OsmRegion
    {
        Id = rel.Id!.Value,
        Name = name,
        NameEn = nameEn,
        AdminLevel = level,
        Iso = iso ?? iso2,
    });
}

Console.Error.WriteLine($"Found {regions.Count} regions, {childLinks.Count} links.");

// ===== 第二步：根据 subarea 链接建立父子树 =====
var regionById = regions.ToDictionary(r => r.Id);

foreach (var (parentId, childId) in childLinks)
{
    if (regionById.TryGetValue(parentId, out var parent) &&
        regionById.TryGetValue(childId, out var child) &&
        parent.AdminLevel < child.AdminLevel) // 防止反向链接
    {
        child.Parent = parent;
        parent.Children.Add(child);
    }
}

// 根节点 = 没有父级的节点
var roots = regions.Where(r => r.Parent == null)
    .OrderBy(r => r.AdminLevel).ThenBy(r => r.Name).ToList();

// ===== 第三步：控制台树形输出 =====
Console.OutputEncoding = System.Text.Encoding.UTF8;
Console.WriteLine($"\n=== Administrative Tree (root: {roots.Count}) ===\n");

foreach (var root in roots)
{
    PrintTreeNode(root, "", true, maxDepth: 4);
}

return 0;

/// <summary>
/// 递归打印树形节点
/// </summary>
/// <param name="region">当前节点</param>
/// <param name="prefix">前缀缩进</param>
/// <param name="isLast">是否为同级最后一个</param>
/// <param name="maxDepth">最大递归深度</param>
static void PrintTreeNode(OsmRegion region, string prefix, bool isLast, int maxDepth)
{
    // 节点连接线：非最后用 ├── ，最后用 └──
    var connector = isLast ? "\\--- " : "+--- ";
    // 英文名（如果有且不同于中文名）
    var en = !string.IsNullOrEmpty(region.NameEn) && region.NameEn != region.Name
        ? $" ({region.NameEn})" : "";
    // 子节点数量
    var kids = region.Children.Count;
    var kidStr = kids > 0 ? $" [{kids} children]" : "";

    Console.WriteLine($"{prefix}{connector}Lv{region.AdminLevel}: {region.Name}{en}{kidStr}");

    // 递归打印子节点，最多 maxDepth 层
    if (region.Children.Count > 0 && maxDepth > 0)
    {
        // 缩进：非最后用 |     ，最后用 （空）
        var nextPrefix = prefix + (isLast ? "    " : "|   ");
        // 每个节点只展示前 8 个子节点，避免刷屏
        var top = region.Children.Take(8).ToList();
        for (int i = 0; i < top.Count; i++)
            PrintTreeNode(top[i], nextPrefix, i == top.Count - 1, maxDepth - 1);
        if (region.Children.Count > 8)
            Console.WriteLine($"{nextPrefix}|   ... ({region.Children.Count - 8} more)");
    }
}

/// <summary>
/// 行政区划节点
/// </summary>
class OsmRegion
{
    public long Id;                   // OSM Relation ID
    public string Name = "";          // 本地语言名称（中文/越南文等）
    public string? NameEn;            // 英文名称
    public int AdminLevel;            // 行政层级（2=国家, 4=省, 6=县, 8=乡镇）
    public string? Iso;               // ISO 编码
    public OsmRegion? Parent;         // 父级区域
    public List<OsmRegion> Children = []; // 子区域列表
}