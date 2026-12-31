using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// The one set of layout rules for both research trees. The editor generator writes its result to the
/// layout JSON files; the panels call it directly when a saved layout is missing or incomplete.
/// </summary>
public static class ResearchTreeLayoutRules
{
    private const int RuntimeIterations = 24000;

    public static List<TreeLayoutNode> Nodes(IEnumerable<TechData> techs) => techs.Where(tech => tech != null).Select(tech => new TreeLayoutNode
    {
        id = tech.name, age = (int)tech.techAge, cost = tech.scienceCost,
        prerequisites = (tech.requiredTechnologies ?? new TechData[0]).Where(item => item != null).Select(item => item.name).ToList()
    }).ToList();

    public static List<TreeLayoutNode> Nodes(IEnumerable<CultureData> cultures) => cultures.Where(culture => culture != null).Select(culture => new TreeLayoutNode
    {
        id = culture.name, age = (int)culture.cultureAge, cost = culture.cultureCost,
        prerequisites = (culture.requiredCultures ?? new CultureData[0]).Where(item => item != null).Select(item => item.name).ToList()
    }).ToList();

    public static TreeLayoutResult Solve(List<TreeLayoutNode> nodes, IList<TreePanoramaPlacement> placements, IList<TreeAgeRegion> ageRegions,
        Vector2 nodeSize, float topPadding, bool runtime = false)
    {
        float width = placements != null ? TreePanorama.Size(placements).x : 0f;
        var regions = (ageRegions ?? new TreeAgeRegion[0]).Where(region => region != null && region.xEnd > region.xStart).Select(region => new TreeLayoutRegion
        {
            startAge = (int)region.startAge, endAge = (int)region.endAge,
            xMin = region.xStart * width, xMax = region.xEnd * width
        }).ToList();
        if (width <= 0f || regions.Count == 0)
        {
            // Without a mural every age receives an equal section.
            regions.Clear();
            for (int i = 0; i < TechAges.Ordered.Length; i++)
                regions.Add(new TreeLayoutRegion { startAge = (int)TechAges.Ordered[i], endAge = (int)TechAges.Ordered[i],
                    xMin = i * nodeSize.x * 7f, xMax = (i + 1) * nodeSize.x * 7f });
        }
        var settings = new TreeLayoutSettings
        {
            nodeWidth = nodeSize.x, nodeHeight = nodeSize.y, height = TreePanorama.LogicalHeight, topPadding = topPadding, bottomPadding = 20f, verticalGap = 20f
        };
        if (runtime) settings.iterations = RuntimeIterations;
        return TreeLayoutSolver.Solve(nodes, regions, settings);
    }
}
