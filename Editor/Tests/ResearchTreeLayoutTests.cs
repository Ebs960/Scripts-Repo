using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

public sealed class ResearchTreeLayoutTests
{
    [Test]
    public void AgeHelpersSkipRemovedDarkAge()
    {
        Assert.AreEqual(TechAge.FeudalAge, TechAges.Next(TechAge.ClassicalAge));
        Assert.AreEqual(2, TechAges.CountInRange(TechAge.ClassicalAge, TechAge.FeudalAge));
        Assert.AreEqual(1, TechAges.IndexInRange(TechAge.ClassicalAge, TechAge.FeudalAge));
    }

    [Test]
    public void AgeRegionsOverridePanoramaSegments()
    {
        var placements = new List<TreePanoramaPlacement>
        {
            new TreePanoramaPlacement { startAge = TechAge.PaleolithicAge, endAge = TechAge.FeudalAge, rect = new Rect(0, 0, 1000, 100) }
        };
        var regions = new[]
        {
            new TreeAgeRegion { startAge = TechAge.ClassicalAge, endAge = TechAge.FeudalAge, xStart = 0.5f, xEnd = 0.7f }
        };

        Assert.AreEqual(600f, TreePanorama.AgeStart(placements, TechAge.FeudalAge, regions), 0.01f);
        Assert.AreEqual(100f, TreePanorama.AgeWidth(placements, TechAge.FeudalAge, regions), 0.01f);
    }

    [Test]
    public void SolverKeepsNodesInRegionsWithoutOverlapsOrBackwardLinks()
    {
        var nodes = new List<TreeLayoutNode>();
        for (int i = 0; i < 12; i++)
        {
            var node = new TreeLayoutNode { id = "N" + i, age = i < 8 ? 0 : 2, cost = i };
            if (i > 0 && i != 8) node.prerequisites.Add("N" + (i - 1));
            if (i == 8) node.prerequisites.Add("N3");
            nodes.Add(node);
        }
        var regions = new List<TreeLayoutRegion>
        {
            new TreeLayoutRegion { startAge = 0, endAge = 1, xMin = 0, xMax = 500 },
            new TreeLayoutRegion { startAge = 2, endAge = 3, xMin = 500, xMax = 1200 }
        };
        var settings = new TreeLayoutSettings { height = 600 };

        var result = TreeLayoutSolver.Solve(nodes, regions, settings);

        CollectionAssert.IsEmpty(result.errors);
        CollectionAssert.IsEmpty(TreeLayoutSolver.Validate(nodes, regions, settings, result.positions));
        foreach (var node in nodes)
        foreach (string prerequisite in node.prerequisites)
            Assert.LessOrEqual(result.positions[prerequisite].x, result.positions[node.id].x, $"{prerequisite} -> {node.id}");
    }
}
