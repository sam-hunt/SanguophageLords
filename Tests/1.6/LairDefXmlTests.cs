using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Verse;
using Xunit;

namespace SanguophageLords.Tests;

/// <summary>
/// Reads the repo's lair def XML as plain text and checks what the game would only report at
/// startup: every class name resolves to a type of the right kind, and every room the layout
/// asks for is defined. Catches a renamed worker or a typo without booting the game.
/// </summary>
public class LairDefXmlTests
{
    private static readonly string DefsRoot = FindDefsRoot();

    private static string FindDefsRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "1.6", "Defs")))
        {
            dir = dir.Parent;
        }
        Assert.NotNull(dir);
        return Path.Combine(dir.FullName, "1.6", "Defs");
    }

    private static IEnumerable<XElement> Defs(string folder, string elementName)
    {
        return Directory.GetFiles(Path.Combine(DefsRoot, folder), "*.xml")
            .SelectMany(file => XDocument.Load(file).Root.Elements(elementName));
    }

    private static Type ModType(string name)
    {
        return typeof(LairRoomWorker).Assembly.GetType(name);
    }

    [Fact]
    public void RoomDefs_NameWorkersThatExist()
    {
        List<XElement> rooms = Defs("LairRoomDefs", "SanguophageLords.LairRoomDef").ToList();
        Assert.NotEmpty(rooms);
        foreach (XElement room in rooms)
        {
            string defName = (string)room.Element("defName");
            string worker = (string)room.Element("workerClass");
            Assert.False(string.IsNullOrEmpty(worker), $"{defName} has no workerClass and would be an empty room");
            Type type = ModType(worker);
            Assert.True(type != null && typeof(LairRoomWorker).IsAssignableFrom(type), $"{defName}: workerClass {worker} is not a LairRoomWorker");
        }
    }

    [Fact]
    public void RoomDefs_UseKnownEnumValues()
    {
        foreach (XElement room in Defs("LairRoomDefs", "SanguophageLords.LairRoomDef"))
        {
            string defName = (string)room.Element("defName");
            AssertEnum<PlanRole>(room, "role", defName);
            AssertEnum<PlanWalls>(room, "walls", defName);
            AssertEnum<PlanAnchor>(room, "anchor", defName);
            AssertEnum<PlanOpening>(room, "entry", defName);
            AssertEnum<LairFloor>(room, "floor", defName);
            foreach (XElement shape in room.Elements("shapes").Elements("li"))
            {
                AssertEnum<RoomShapeKind>(shape, "kind", defName);
            }
        }
    }

    private static void AssertEnum<T>(XElement parent, string field, string defName) where T : struct
    {
        string value = (string)parent.Element(field);
        Assert.True(value == null || Enum.TryParse(value, out T _), $"{defName}: {field} '{value}' is not a {typeof(T).Name}");
    }

    [Fact]
    public void Layouts_AskOnlyForDefinedRooms()
    {
        var defined = new HashSet<string>(Defs("LairRoomDefs", "SanguophageLords.LairRoomDef").Select(r => (string)r.Element("defName")));
        Assert.Equal(defined.Count, Defs("LairRoomDefs", "SanguophageLords.LairRoomDef").Count());
        var asked = new HashSet<string>();
        foreach (XElement layout in Defs("LairLayoutDefs", "SanguophageLords.LairLayoutDef"))
        {
            foreach (string spine in new[] { "entranceHall", "forecourt", "vestibule", "processional", "sanctum", "corridor" })
            {
                asked.Add((string)layout.Element(spine));
            }
            foreach (XElement entry in layout.Elements("rooms").Elements("li"))
            {
                asked.Add((string)entry.Element("room"));
            }
        }
        Assert.All(asked, name => Assert.Contains(name, defined));
        // A room def nothing asks for is dead weight, or a line someone forgot to add.
        Assert.All(defined, name => Assert.Contains(name, asked));
    }

    [Fact]
    public void RoomDefs_NameCratesThatExist()
    {
        var crates = new HashSet<string>(Defs("ThingDefs", "ThingDef")
            .Where(def => ((string)def.Attribute("ParentName") ?? "").Contains("Crate"))
            .Select(def => (string)def.Element("defName"))
            .Where(name => name != null));
        Assert.NotEmpty(crates);
        var used = new HashSet<string>();
        foreach (XElement room in Defs("LairRoomDefs", "SanguophageLords.LairRoomDef"))
        {
            string defName = (string)room.Element("defName");
            foreach (XElement entry in room.Elements("crates").Elements("li"))
            {
                string crate = (string)entry.Element("crate");
                Assert.True(crates.Contains(crate), $"{defName}: crate '{crate}' is not a lair crate ThingDef");
                Assert.True(float.TryParse((string)entry.Element("chance") ?? "1", System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float chance) && chance > 0f && chance <= 1f, $"{defName}: crate chance must be in (0, 1]");
                used.Add(crate);
            }
        }
        // A crate no room may hold never appears in a lair.
        Assert.All(crates, name => Assert.Contains(name, used));
    }

    [Fact]
    public void Crates_NameContentsAndTexturesThatExist()
    {
        var contents = new HashSet<string>(Defs("ThingSetMakerDefs", "ThingSetMakerDef").Select(def => (string)def.Element("defName")));
        string textures = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(DefsRoot)), "Textures");
        foreach (XElement def in Defs("ThingDefs", "ThingDef").Where(d => ((string)d.Attribute("ParentName") ?? "").Contains("Crate") && d.Element("defName") != null))
        {
            string defName = (string)def.Element("defName");
            string loot = (string)def.Elements("comps").Elements("li").Elements("contents").FirstOrDefault();
            Assert.True(loot != null && contents.Contains(loot), $"{defName}: contents '{loot}' is not a ThingSetMakerDef of this mod");
            var paths = new List<string> { (string)def.Element("graphicData")?.Element("texPath") };
            paths.AddRange(def.Elements("modExtensions").Elements("li").Elements("openGraphicData").Elements("texPath").Select(e => e.Value));
            Assert.Equal(2, paths.Count);
            foreach (string texPath in paths)
            {
                Assert.True(texPath != null && File.Exists(Path.Combine(textures, texPath.Replace('/', Path.DirectorySeparatorChar) + ".png")), $"{defName}: no texture at Textures/{texPath}.png");
            }
        }
    }

    private static IEnumerable<XElement> BookDefs()
    {
        return Defs("ThingDefs", "ThingDef").Where(def => (string)def.Attribute("ParentName") == "BookBase");
    }

    [Fact]
    public void Books_NameDoersThatExist_AndCrumbleLast()
    {
        Assert.NotEmpty(BookDefs());
        foreach (XElement def in BookDefs())
        {
            string defName = (string)def.Element("defName");
            List<string> doers = def.Elements("comps").Elements("li").Elements("doers").Elements("li")
                .Select(li => (string)li.Attribute("Class")).ToList();
            Assert.NotEmpty(doers);
            foreach (string doer in doers.Where(name => name.StartsWith("SanguophageLords.")))
            {
                Type type = ModType(doer);
                Assert.True(type != null && typeof(RimWorld.BookOutcomeProperties).IsAssignableFrom(type), $"{defName}: {doer} is not a BookOutcomeProperties");
            }
            // The crumbling doer destroys the book from inside the loop over the doers.
            int crumble = doers.IndexOf(typeof(BookOutcomeProperties_Crumble).FullName);
            Assert.True(crumble < 0 || crumble == doers.Count - 1, $"{defName}: BookOutcomeProperties_Crumble must be the last doer");
        }
    }

    /// <summary>
    /// A book may borrow Core's art for a view it has none of its own for; every other path
    /// must be a texture of this mod, with the three facings a Graphic_Multi loads.
    /// </summary>
    [Fact]
    public void Books_NameTexturesThatExist()
    {
        string textures = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(DefsRoot)), "Textures");
        string[] core = { "Things/Item/Book/Novel/", "Things/Item/Book/Schematic/", "Things/Item/Book/Textbook/" };
        foreach (XElement def in BookDefs())
        {
            string defName = (string)def.Element("defName");
            foreach (XElement graphic in def.Descendants().Where(e => e.Element("texPath") != null))
            {
                string texPath = (string)graphic.Element("texPath");
                if (core.Any(texPath.StartsWith))
                {
                    continue;
                }
                string[] suffixes = (string)graphic.Element("graphicClass") == "Graphic_Multi" ? new[] { "_north", "_east", "_south" } : new[] { "" };
                foreach (string suffix in suffixes)
                {
                    string file = texPath.Replace('/', Path.DirectorySeparatorChar) + suffix + ".png";
                    Assert.True(File.Exists(Path.Combine(textures, file)), $"{defName}: no texture at Textures/{texPath}{suffix}.png");
                }
            }
            string icon = (string)def.Element("uiIconPath");
            Assert.True(icon == null || core.Any(icon.StartsWith) || File.Exists(Path.Combine(textures, icon.Replace('/', Path.DirectorySeparatorChar) + ".png")), $"{defName}: no texture at Textures/{icon}.png");
        }
    }

    [Fact]
    public void GenSteps_NameClassesThatExist()
    {
        foreach (XElement step in Defs("GenStepDefs", "GenStepDef"))
        {
            string name = (string)step.Element("genStep").Attribute("Class");
            Type type = ModType(name);
            Assert.True(type != null && typeof(GenStep).IsAssignableFrom(type), $"{(string)step.Element("defName")}: {name} is not a GenStep");
        }
    }

    [Fact]
    public void MapGenerator_ListsEveryLairStep()
    {
        var listed = new HashSet<string>(Defs("MapGeneratorDefs", "MapGeneratorDef").Elements("genSteps").Elements("li").Select(li => li.Value));
        foreach (XElement step in Defs("GenStepDefs", "GenStepDef"))
        {
            Assert.Contains((string)step.Element("defName"), listed);
        }
    }
}
