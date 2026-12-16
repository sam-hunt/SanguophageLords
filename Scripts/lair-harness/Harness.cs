using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace SLHarness
{
    // Throwaway harness. Contract with run.sh: params.txt (key=value) is read from
    // <SaveData>/SLHarness/, every output goes to <SaveData>/SLHarness/out/, and the line
    // "[SL-Harness] DONE" ends the run (then Root.Shutdown()).
    //
    // Capture modes, all attempted every run, each in its own try/catch:
    //   (c) schematic PNG + (d) ASCII dump + stats  -> managed code only, no render APIs.
    //   (a) Progress Renderer full-map render       -> only if that mod is in the list (reflection).
    //   (b) one zoomed-out ScreenCapture screenshot -> the whole map fits one frame (orthographic
    //       camera, RootSize = half the visible height in cells); run.sh crops it to the map.
    public class HarnessMod : Mod
    {
        public HarnessMod(ModContentPack content) : base(content)
        {
            DebugSettings.pauseOnError = false;
            Prefs.AutomaticPauseMode = AutomaticPauseMode.Never;
            Log.Message("[SL-Harness] mod loaded");
        }
    }

    public class GameComponent_Harness : GameComponent
    {
        static int phase, frames;
        static Map lairMap;
        static string outDir, prDir;
        static Dictionary<string, string> prm = new Dictionary<string, string>();
        static string shotPath;
        static bool prRequested;
        static DateTime prStart;

        public GameComponent_Harness(Game game) { }

        static void L(string s) => Log.Message("[SL-Harness] " + s);

        static void Step(string name, Action a)
        {
            try { a(); }
            catch (Exception e) { L($"EXCEPTION in step {name}: {e}"); }
        }

        static string P(string key, string def) => prm.TryGetValue(key, out string v) && v.Length > 0 ? v : def;
        static int PI(string key, int def) => int.TryParse(P(key, ""), out int v) ? v : def;
        static bool PB(string key, bool def) => P(key, def ? "1" : "0") == "1";

        public override void StartedNewGame() { DebugSettings.pauseOnError = false; }

        public override void GameComponentUpdate()
        {
            if (Current.ProgramState != ProgramState.Playing || phase >= 100) return;
            Map map = Find.CurrentMap;
            if (map == null) return;
            if (phase == 0)
            {
                // Let the colony map finish initialising before touching anything.
                if (Find.TickManager.Paused) Find.TickManager.TogglePaused();
                Find.TickManager.CurTimeSpeed = TimeSpeed.Superfast;
                if (Find.TickManager.TicksGame < 30) return;
            }
            try { Run(map); }
            catch (Exception e) { L($"EXCEPTION in phase {phase}: {e}"); phase = 90; frames = 0; }
        }

        static void Run(Map map)
        {
            frames++;
            switch (phase)
            {
                case 0:
                    Step("init", Init);
                    Step("generate", () => Generate(map));
                    phase = 1; frames = 0;
                    break;
                case 1:
                    // Static products first: they need no rendering.
                    if (frames == 1 && PB("probe", true)) Step("probe-setup", ProbeSetup);
                    if (frames < 40) break;
                    if (PB("probe", true) && probeDone == false) Step("probe", ProbeMeasure);
                    if (lairMap != null)
                    {
                        Step("ascii", () => WriteAscii(lairMap));
                        Step("schematic", () => WriteSchematic(lairMap));
                        Step("stats", () => LogStats(lairMap));
                    }
                    phase = lairMap != null ? 2 : 90; frames = 0;
                    break;
                case 2:
                    // Switch to the lair, let its map mesh build for a few frames, then (a) if available.
                    if (frames == 1) Step("switch", SwitchToLair);
                    if (frames == 30)
                    {
                        if (PB("pr", true) && ProgressRendererLoaded()) Step("pr-start", StartProgressRenderer);
                        else L("(a) Progress Renderer not loaded or disabled, skipping");
                    }
                    if (frames > 30 && (!prRequested || PrFinished() || (DateTime.UtcNow - prStart).TotalSeconds > PI("prtimeout", 90)))
                    { phase = 3; frames = 0; }
                    break;
                case 3:
                    if (frames == 1) Step("camera", SetupCamera);
                    if (frames == 70) Step("light", () => LightReport(lairMap));
                    if (frames == 90) Step("shot", Shot);
                    if (frames > 240)
                    {
                        Step("shot-check", () => L($"(b) screenshot exists={File.Exists(shotPath)} path={shotPath}"));
                        if (PB("crates", false) && lairMap != null) Step("crates", () => CheckCrates(lairMap));
                        if (PB("books", false) && lairMap != null) Step("books", () => CheckBooks(lairMap));
                        phase = readTome != null ? 4 : 90; frames = 0;
                    }
                    break;
                case 4:
                    // books=1: wait for the ordered reading job to read the tome to pieces.
                    if (frames % 60 == 0) Step("books-trace", TraceRead);
                    if (!readTome.Destroyed && frames < PI("readframes", 1500)) break;
                    Step("books-read", ReportRead);
                    phase = 90; frames = 0;
                    break;
                case 90:
                    if (frames < 30) break;
                    L("DONE");
                    phase = 100;
                    Root.Shutdown();
                    break;
            }
        }

        static void Init()
        {
            string baseDir = Path.Combine(GenFilePaths.SaveDataFolderPath, "SLHarness");
            outDir = Path.Combine(baseDir, "out");
            prDir = Path.Combine(outDir, "pr");
            Directory.CreateDirectory(outDir);
            Directory.CreateDirectory(prDir);
            string pf = Path.Combine(baseDir, "params.txt");
            if (File.Exists(pf))
                foreach (string line in File.ReadAllLines(pf))
                {
                    int i = line.IndexOf('=');
                    if (i > 0 && !line.TrimStart().StartsWith("#")) prm[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
                }
            L($"params: {string.Join(" ", prm.Select(kv => kv.Key + "=" + kv.Value))}");
            L($"env: screen={Screen.width}x{Screen.height} colonyMap={Find.CurrentMap.Size} biotech={ModsConfig.BiotechActive} odyssey={ModsConfig.OdysseyActive} anomaly={ModsConfig.AnomalyActive}");

            // Keep the capture clean and deterministic.
            Prefs.EdgeScreenScroll = false;
            Prefs.ZoomToMouse = false;
            Prefs.RunInBackground = true;
        }

        // ---- generation --------------------------------------------------------------------

        static void Generate(Map source)
        {
            int seed = PI("seed", 12345);
            string size = P("size", "150");
            int w, h;
            int x = size.IndexOf('x');
            if (x > 0) { w = int.Parse(size.Substring(0, x)); h = int.Parse(size.Substring(x + 1)); }
            else { w = h = int.Parse(size); }
            string defName = P("def", "SL_Lair");
            MapGeneratorDef def = DefDatabase<MapGeneratorDef>.GetNamed(defName);

            // Pocket-map seed = HashCombineInt(world seed, parent.ID) (MapGenerator.GenerateMap,
            // isPocketMap branch), so pinning both pins the map. The quicktest world seed is random.
            Find.World.info.seedString = "slharness-" + seed;

            MapPortal portal = null;
            IEnumerable<GenStepWithParams> extra = null;
            if (PB("portal", true))
                Step("portal", () =>
                {
                    portal = SpawnPortal(source);
                    if (portal != null)
                    {
                        MethodInfo m = typeof(MapPortal).GetMethod("GetExtraGenSteps", BindingFlags.NonPublic | BindingFlags.Instance);
                        extra = (IEnumerable<GenStepWithParams>)m?.Invoke(portal, null);
                    }
                });
            // Light-report capture step: runs after every lair step and copies the room plan out
            // before MapGenerator clears its working data (LairSite is generation-time only).
            var capDef = new GenStepDef { defName = "SLH_Capture", order = 5000f, genStep = new GenStep_HarnessCapture() };
            capDef.genStep.def = capDef;
            extra = (extra ?? Enumerable.Empty<GenStepWithParams>()).Concat(new[] { new GenStepWithParams(capDef, default(GenStepParams)) }).ToList();
            L($"generating {defName} size={w}x{h} seed={seed} portal={(portal != null ? portal.def.defName + " stuff=" + portal.Stuff?.defName : "none")}");

            var parent = (PocketMapParent)WorldObjectMaker.MakeWorldObject(WorldObjectDefOf.PocketMap);
            parent.ID = seed;
            parent.sourceMap = source;
            parent.mapGenerator = def;
            PocketMapUtility.currentlyGeneratingPortal = portal;
            DateTime t0 = DateTime.UtcNow;
            try
            {
                lairMap = MapGenerator.GenerateMap(new IntVec3(w, 1, h), parent, def, extra, null, isPocketMap: true);
            }
            finally { PocketMapUtility.currentlyGeneratingPortal = null; }
            Find.World.pocketMaps.Add(parent);
            L($"generated in {(DateTime.UtcNow - t0).TotalSeconds:F1}s: map id={lairMap.uniqueID} size={lairMap.Size} exitLinked={(portal != null && portal.exit != null && portal.exit.Map == lairMap)}");
        }

        static MapPortal SpawnPortal(Map source)
        {
            ThingDef pd = DefDatabase<ThingDef>.GetNamedSilentFail("SL_AncientStairwell");
            if (pd == null) { L("portal def SL_AncientStairwell not found"); return null; }
            ThingDef stuff = DefDatabase<ThingDef>.GetNamedSilentFail("BlocksGranite");
            IntVec3 c = source.Center;
            foreach (IntVec3 cell in CellRect.CenteredOn(c, 4))
            {
                foreach (Thing t in cell.GetThingList(source).ToList())
                    if (!(t is Pawn) && t.def.destroyable) t.Destroy();
            }
            Thing thing = ThingMaker.MakeThing(pd, pd.MadeFromStuff ? stuff : null);
            GenSpawn.Spawn(thing, c, source);
            return thing as MapPortal;
        }

        static void SwitchToLair()
        {
            Current.Game.CurrentMap = lairMap;
            if (PB("clearfog", true)) lairMap.fogGrid.ClearAllFog();
            Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
            if (PB("bright", true))
            {
                // Pocket caves are unlit; without this the capture is nearly black.
                DebugViewSettings.drawLightingOverlay = false;
                DebugViewSettings.drawDarknessOverlay = false;
            }
            Find.PlaySettings.showRoofOverlay = PB("roofs", false);
            Find.WindowStack.Windows.ToList().ForEach(win => Find.WindowStack.TryRemove(win, true));
            L("switched current map to the lair");
        }

        // ---- (a) Progress Renderer ------------------------------------------------------------

        static bool ProgressRendererLoaded() =>
            LoadedModManager.RunningModsListForReading.Any(m => m.PackageIdPlayerFacing.ToLowerInvariant().StartsWith("neptimus7.progressrenderer"));

        static void SetStatic(Type t, string field, object value)
        {
            FieldInfo f = t.GetField(field, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (f == null) { L($"(a) PrModSettings.{field} missing"); return; }
            f.SetValue(null, f.FieldType.IsEnum ? Enum.Parse(f.FieldType, value.ToString()) : Convert.ChangeType(value, f.FieldType));
        }

        static void StartProgressRenderer()
        {
            Type st = GenTypes.GetTypeInAnyAssembly("ProgressRenderer.PrModSettings");
            Type rm = GenTypes.GetTypeInAnyAssembly("ProgressRenderer.MapComponent_RenderManager");
            if (st == null || rm == null) { L("(a) Progress Renderer types not found"); return; }
            SetStatic(st, "ExportPath", prDir);
            SetStatic(st, "Encoding", "UnityPNG");
            SetStatic(st, "ScaleOutputImage", true);
            SetStatic(st, "OutputImageFixedHeight", PI("maxpx", 2000));
            SetStatic(st, "RenderNonPlayerHomes", true);
            SetStatic(st, "RenderFeedback", "None");
            SetStatic(st, "RenderWeather", false);
            SetStatic(st, "RenderGameConditions", false);
            SetStatic(st, "RenderZones", false);
            SetStatic(st, "RenderDesignations", false);
            MethodInfo trig = rm.GetMethod("TriggerCurrentMapManualRendering", BindingFlags.Public | BindingFlags.Static);
            if (trig == null) { L("(a) TriggerCurrentMapManualRendering missing"); return; }
            prStart = DateTime.UtcNow;
            prRequested = true;
            trig.Invoke(null, new object[] { true });
            L("(a) Progress Renderer full-map render requested -> " + prDir);
        }

        static bool PrFinished()
        {
            // The encoder runs on a worker thread; a non-empty png that stops growing is done.
            var f = new DirectoryInfo(prDir).GetFiles("*.png", SearchOption.AllDirectories).FirstOrDefault(x => x.Length > 0);
            if (f == null) return false;
            long a = f.Length;
            System.Threading.Thread.Sleep(200);
            f.Refresh();
            bool done = f.Length == a;
            if (done) L($"(a) Progress Renderer wrote {f.FullName} ({f.Length} bytes)");
            return done;
        }

        // ---- (b) zoomed-out screenshot ----------------------------------------------------------

        static void SetupCamera()
        {
            Map map = lairMap;
            float sw = Screen.width, sh = Screen.height;
            float aspect = sw / sh;
            // Orthographic: the view is 2*RootSize cells tall and 2*RootSize*aspect wide.
            float r = Math.Max(map.Size.z / 2f, map.Size.x / (2f * aspect)) + 0.5f;
            Find.CameraDriver.config.sizeRange.max = Math.Max(Find.CameraDriver.config.sizeRange.max, r + 1f);
            Find.CameraDriver.SetRootPosAndSize(new Vector3(map.Size.x / 2f, 15f, map.Size.z / 2f), r);
            Find.ScreenshotModeHandler.Active = true;
            float cellPx = sh / (2f * r);
            float cw = map.Size.x * cellPx, ch = map.Size.z * cellPx;
            // crop rect (top-left origin, screenshot pixels) for run.sh
            File.WriteAllText(Path.Combine(outDir, "crop.txt"),
                string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0} {1} {2} {3}\n",
                    (int)Math.Round((sw - cw) / 2f), (int)Math.Round((sh - ch) / 2f), (int)Math.Round(cw), (int)Math.Round(ch)));
            L($"(b) camera rootSize={r:F1} cellPx={cellPx:F2} screen={sw}x{sh} crop={(sw - cw) / 2f:F0},{(sh - ch) / 2f:F0} {cw:F0}x{ch:F0}");
        }

        static void Shot()
        {
            shotPath = Path.Combine(outDir, "sl-lair-screen.png");
            if (File.Exists(shotPath)) File.Delete(shotPath);
            L($"(b) camera now rootSize={Find.CameraDriver.RootSize:F1} pos={Find.CameraDriver.MapPosition}");
            ScreenCapture.CaptureScreenshot(shotPath);
            L("(b) ScreenCapture requested -> " + shotPath);
        }


        // ---- light report ---------------------------------------------------------------------------

        sealed class CapRoom
        {
            public int Id; public string Def, Role, Shape, Walls; public IntVec3 Center, Door; public bool HasDoor;
            public List<IntVec3> Cells = new List<IntVec3>(); public CellRect Bounds; public string Entry;
        }
        static readonly List<CapRoom> capRooms = new List<CapRoom>();

        static object Mem(object o, string n)
        {
            if (o == null) return null;
            Type t = o.GetType();
            const BindingFlags f = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            PropertyInfo p = t.GetProperty(n, f);
            if (p != null) return p.GetValue(o, null);
            FieldInfo fi = t.GetField(n, f);
            return fi?.GetValue(o);
        }

        public class GenStep_HarnessCapture : GenStep
        {
            public override int SeedPart => 918273;
            public override void Generate(Map map, GenStepParams parms)
            {
                try
                {
                    Type st = GenTypes.GetTypeInAnyAssembly("SanguophageLords.LairSite");
                    object site = st?.GetProperty("Current", BindingFlags.Public | BindingFlags.Static)?.GetValue(null, null);
                    if (site == null) { L("capture: no LairSite"); return; }
                    object plan = Mem(site, "Plan");
                    var conns = ((System.Collections.IEnumerable)Mem(plan, "Connections")).Cast<object>().ToList();
                    foreach (object pr in (System.Collections.IEnumerable)Mem(plan, "Rooms"))
                    {
                        var r = new CapRoom();
                        r.Id = (int)Mem(pr, "Id");
                        object src = Mem(Mem(pr, "Request"), "Source");
                        r.Def = (src as Def)?.defName ?? (src?.ToString() ?? "?");
                        r.Role = Mem(pr, "Role")?.ToString(); r.Shape = Mem(pr, "Shape")?.ToString(); r.Walls = Mem(pr, "Walls")?.ToString();
                        r.Center = (IntVec3)Mem(pr, "Center"); r.Bounds = (CellRect)Mem(pr, "Bounds");
                        r.Entry = Mem(pr, "EntrySide")?.ToString();
                        foreach (object c in (System.Collections.IEnumerable)Mem(pr, "Cells")) r.Cells.Add((IntVec3)c);
                        foreach (object cn in conns)
                            if ((int)Mem(cn, "To") == r.Id)
                            {
                                var cells = ((System.Collections.IEnumerable)Mem(cn, "Cells")).Cast<IntVec3>().ToList();
                                if (cells.Count > 0) { r.Door = cells[cells.Count / 2]; r.HasDoor = true; break; }
                            }
                        capRooms.Add(r);
                    }
                    L($"capture: {capRooms.Count} plan rooms");
                }
                catch (Exception e) { L("capture EXCEPTION " + e); }
            }
        }

        const float Lit = 0.3f;

        static float Glow(Map map, IntVec3 c) => map.glowGrid.GroundGlowAt(c, false, true);

        static bool Blocked(Map map, IntVec3 c)
        {
            Building e = c.GetEdifice(map);
            return e != null && e.def.passability == Traversability.Impassable && !e.def.IsDoor;
        }

        static void LightReport(Map map)
        {
            var sb = new StringBuilder();
            void Out(string s) { sb.AppendLine(s); L("light: " + s); }
            if (capRooms.Count == 0) { Out("no captured rooms (lair not planned?)"); }
            var roomIdx = new int[map.Size.x * map.Size.z];
            for (int i = 0; i < roomIdx.Length; i++) roomIdx[i] = -1;
            for (int i = 0; i < capRooms.Count; i++)
                foreach (IntVec3 c in capRooms[i].Cells) roomIdx[map.cellIndices.CellToIndex(c)] = i;
            var torches = map.listerThings.AllThings.Where(t => t.def == ThingDefOf.SanguphageMeetingTorch).ToList();
            var columns = map.listerThings.AllThings.Where(t => t.def == ThingDefOf.Column).ToList();
            Out($"map glow check: threshold={Lit} torches={torches.Count} columns={columns.Count} (ignoreSky, roof thick; drawLightingOverlay switches do not touch the glow grid)");
            Out("ROOM id def role shape walls bounds center cells floor dark torches columns | darkCentroid door along(+=toward door) across");
            int totalDark = 0, totalFloor = 0;
            foreach (CapRoom r in capRooms)
            {
                int floor = 0, dark = 0;
                var darkCells = new List<IntVec3>();
                foreach (IntVec3 c in r.Cells)
                {
                    if (Blocked(map, c)) continue;
                    floor++;
                    if (Glow(map, c) < Lit) { dark++; darkCells.Add(c); }
                }
                var rt = torches.Where(t => roomIdx[map.cellIndices.CellToIndex(t.Position)] == capRooms.IndexOf(r)).ToList();
                var rc = columns.Where(t => roomIdx[map.cellIndices.CellToIndex(t.Position)] == capRooms.IndexOf(r)).ToList();
                string where = "";
                if (dark > 0)
                {
                    float mx = (float)darkCells.Average(c => c.x), mz = (float)darkCells.Average(c => c.z);
                    where = $"darkCentroid=({mx:F1},{mz:F1})";
                    if (r.HasDoor)
                    {
                        float dx = r.Door.x - r.Center.x, dz = r.Door.z - r.Center.z;
                        float len = Mathf.Max(0.001f, Mathf.Sqrt(dx * dx + dz * dz));
                        float ux = dx / len, uz = dz / len;
                        float px = mx - r.Center.x, pz = mz - r.Center.z;
                        float along = px * ux + pz * uz, across = px * -uz + pz * ux;
                        where += $" door=({r.Door.x},{r.Door.z}) along={along:F1} across={across:F1}";
                    }
                }
                Out($"ROOM {r.Id} {r.Def} {r.Role} {r.Shape} {r.Walls} bounds={r.Bounds} center=({r.Center.x},{r.Center.z}) cells={r.Cells.Count} floor={floor} dark={dark} torches={rt.Count} columns={rc.Count} | {where}");
                Out("   torches: " + string.Join(" ", rt.Select(t => $"({t.Position.x},{t.Position.z})")));
                Out("   columns: " + string.Join(" ", rc.Select(t => $"({t.Position.x},{t.Position.z})")));
                totalDark += dark; totalFloor += floor;
            }
            Out($"TOTAL room floor={totalFloor} dark={totalDark}");

            // ASCII: # blocked, D door, T torch, C column, b other solid furniture, . lit room floor,
            // x dark room floor, , lit floor outside rooms, : dark floor outside rooms.
            var asc = new StringBuilder();
            asc.AppendLine($"# light map {map.Size.x}x{map.Size.z}; lit threshold {Lit}. # wall/rock D door T torch C column b furniture . lit room floor x DARK room floor , lit other floor : dark other floor");
            var tpos = new HashSet<IntVec3>(torches.Select(t => t.Position));
            var cpos = new HashSet<IntVec3>(columns.Select(t => t.Position));
            for (int z = map.Size.z - 1; z >= 0; z--)
            {
                for (int x = 0; x < map.Size.x; x++)
                {
                    var c = new IntVec3(x, 0, z);
                    char ch;
                    Building e = c.GetEdifice(map);
                    if (tpos.Contains(c)) ch = 'T';
                    else if (cpos.Contains(c)) ch = 'C';
                    else if (e != null && e.def.IsDoor) ch = 'D';
                    else if (e != null && e.def.passability == Traversability.Impassable) ch = '#';
                    else if (c.GetThingList(map).Any(t => t.def.category == ThingCategory.Building && t.def.passability != Traversability.Standable)) ch = 'b';
                    else
                    {
                        bool inRoom = roomIdx[map.cellIndices.CellToIndex(c)] >= 0;
                        bool lit = Glow(map, c) >= Lit;
                        ch = inRoom ? (lit ? '.' : 'x') : (lit ? ',' : ':');
                    }
                    asc.Append(ch);
                }
                asc.Append(" z=").Append(z).AppendLine();
            }
            File.WriteAllText(Path.Combine(outDir, "sl-lair.light.txt"), sb.ToString() + "\n" + asc);
            L("light: report written to sl-lair.light.txt");
        }

        // ---- single-torch probe on the colony map ----------------------------------------------------

        static bool probeDone;
        static Thing probeTorch;
        static IntVec3 probeAt;
        static Map probeMap;
        const int ProbeR = 16;

        static void ProbeSetup()
        {
            probeMap = Find.CurrentMap;
            probeAt = probeMap.Center + new IntVec3(0, 0, 40);
            if (!probeAt.InBounds(probeMap)) probeAt = probeMap.Center + new IntVec3(40, 0, 0);
            foreach (IntVec3 c in CellRect.CenteredOn(probeAt, ProbeR).ClipInsideMap(probeMap))
            {
                foreach (Thing t in c.GetThingList(probeMap).ToList()) if (!(t is Pawn) && t.def.destroyable) t.Destroy();
            }
            probeTorch = GenSpawn.Spawn(ThingMaker.MakeThing(ThingDefOf.SanguphageMeetingTorch), probeAt, probeMap);
            // a column 3 cells west of the torch, to see whether it shadows the row behind it
            ThingDef stuff = DefDatabase<ThingDef>.GetNamedSilentFail("BlocksGranite");
            GenSpawn.Spawn(ThingMaker.MakeThing(ThingDefOf.Column, stuff), probeAt + new IntVec3(-3, 0, 0), probeMap);
            L($"probe: torch at {probeAt} on colony map");
        }

        static void ProbeMeasure()
        {
            probeDone = true;
            Map m = probeMap;
            var sb = new StringBuilder();
            sb.AppendLine($"# probe: lone torch at ({probeAt.x},{probeAt.z}); value = glow*100 per cell (ignoreSky), centre row is the torch row; column C at dx=-3");
            for (int dz = ProbeR / 2 * 2 - 0; dz >= -ProbeR; dz--)
            {
                var row = new StringBuilder();
                for (int dx = -ProbeR; dx <= ProbeR; dx++)
                {
                    IntVec3 c = probeAt + new IntVec3(dx, 0, dz);
                    if (!c.InBounds(m)) { row.Append("  . "); continue; }
                    if (dx == 0 && dz == 0) { row.Append("  T "); continue; }
                    if (dx == -3 && dz == 0) { row.Append("  C "); continue; }
                    row.Append(Mathf.RoundToInt(Glow(m, c) * 100f).ToString().PadLeft(3)).Append(' ');
                }
                sb.AppendLine(row.ToString());
            }
            // radial summary: for each distance the max glow among cells at exactly that Chebyshev/Euclid distance, unshadowed (east half-plane, clear of column)
            sb.AppendLine("# east row (dz=0): " + string.Join(" ", Enumerable.Range(1, ProbeR).Select(d => $"{d}:{Glow(m, probeAt + new IntVec3(d, 0, 0)):F2}")));
            sb.AppendLine("# west row behind column (dz=0): " + string.Join(" ", Enumerable.Range(1, ProbeR).Select(d => $"{d}:{Glow(m, probeAt + new IntVec3(-d, 0, 0)):F2}")));
            sb.AppendLine("# north col (dx=0): " + string.Join(" ", Enumerable.Range(1, ProbeR).Select(d => $"{d}:{Glow(m, probeAt + new IntVec3(0, 0, d)):F2}")));
            // largest Euclidean distance at which a cell in the unobstructed east half (dx>=1) still reads >= Lit
            double best = 0, bestRound = 0;
            for (int dx = 1; dx <= ProbeR; dx++)
                for (int dz = -ProbeR; dz <= ProbeR; dz++)
                {
                    double d = Math.Sqrt(dx * dx + dz * dz);
                    if (Glow(m, probeAt + new IntVec3(dx, 0, dz)) >= Lit) best = Math.Max(best, d);
                }
            sb.AppendLine($"# max Euclid distance with glow >= {Lit} (east half-plane): {best:F2}");
            ThingDef td = ThingDefOf.SanguphageMeetingTorch;
            var gl = td.GetCompProperties<CompProperties_Glower>();
            sb.AppendLine($"# torch def glowRadius={gl?.glowRadius} overlightRadius={gl?.overlightRadius} glowColor={gl?.glowColor}");
            File.WriteAllText(Path.Combine(outDir, "probe-light.txt"), sb.ToString());
            L($"probe: written; maxDistLit={best:F2} glowRadius={gl?.glowRadius}");
            probeTorch.Destroy();
        }

        // ---- (d) ASCII dump -----------------------------------------------------------------

        enum K : byte { Floor, Water, Rock, Ore, Wall, Door, Building, Plant, Item, Pawn, Portal, Void }

        static readonly char[] Ch = { '.', '~', '#', '$', 'W', 'D', 'B', 'p', 'i', '@', 'E', ' ' };

        static K Classify(Map map, IntVec3 c, out Thing top)
        {
            top = null;
            TerrainDef t = c.GetTerrain(map);
            K k = t != null && t.IsWater ? K.Water : K.Floor;
            Building ed = c.GetEdifice(map);
            if (ed != null)
            {
                top = ed;
                if (ed is MapPortal || ed.def.defName.StartsWith("SL_Ancient")) return K.Portal;
                if (ed.def.building != null && ed.def.building.isNaturalRock)
                    return ed.def.building.isResourceRock ? K.Ore : K.Rock;
                if (ed.def.IsDoor) return K.Door;
                if (ed.def.passability == Traversability.Impassable) return K.Wall;
                k = K.Building;
            }
            foreach (Thing th in c.GetThingList(map))
            {
                if (th == ed) continue;
                if (th is Pawn) { top = th; return K.Pawn; }
                if (th.def.category == ThingCategory.Building && th.def.passability != Traversability.Standable) { top = th; k = K.Building; }
                else if (th.def.category == ThingCategory.Plant && k < K.Plant) { top = th; k = K.Plant; }
                else if (th.def.category == ThingCategory.Item && k < K.Item) { top = th; k = K.Item; }
            }
            return k;
        }

        static void WriteAscii(Map map)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"# {map.Size.x}x{map.Size.z}, top row = max z, one char per cell. Legend: . floor/ground ~ water # rock $ ore W wall D door B building p plant i item @ pawn E portal/exit");
            for (int z = map.Size.z - 1; z >= 0; z--)
            {
                for (int x = 0; x < map.Size.x; x++) sb.Append(Ch[(int)Classify(map, new IntVec3(x, 0, z), out _)]);
                sb.Append(" z=").Append(z).AppendLine();
            }
            File.WriteAllText(Path.Combine(outDir, "sl-lair.ascii.txt"), sb.ToString());
            L("(d) ASCII dump written");
        }

        // ---- (c) schematic PNG (pure managed) -------------------------------------------------------

        static byte B(float v) => (byte)Math.Max(0, Math.Min(255, (int)(v * 255f + 0.5f)));

        static void WriteSchematic(Map map)
        {
            int target = PI("maxpx", 2000);
            int w = map.Size.x, h = map.Size.z;
            int k = Math.Max(2, target / Math.Max(w, h));
            int W = w * k, H = h * k;
            byte[] rgb = new byte[W * H * 3];
            for (int cz = 0; cz < h; cz++)
                for (int cx = 0; cx < w; cx++)
                {
                    var c = new IntVec3(cx, 0, cz);
                    K kind = Classify(map, c, out Thing top);
                    TerrainDef t = c.GetTerrain(map);
                    float tr = 0.45f, tg = 0.40f, tb = 0.35f;
                    if (t != null) { tr = t.color.r; tg = t.color.g; tb = t.color.b; }
                    float r = tr * 0.8f + 0.1f, g = tg * 0.8f + 0.1f, b = tb * 0.8f + 0.1f; // terrain base
                    switch (kind)
                    {
                        case K.Water: r = 0.15f; g = 0.35f; b = 0.75f; break;
                        case K.Rock: r = 0.18f; g = 0.19f; b = 0.21f; break;
                        case K.Ore: r = 0.85f; g = 0.75f; b = 0.20f; break;
                        case K.Wall: r = 0.55f; g = 0.30f; b = 0.18f; break;
                        case K.Door: r = 0.95f; g = 0.85f; b = 0.30f; break;
                        case K.Building: r = 0.90f; g = 0.50f; b = 0.15f; break;
                        case K.Plant: r = 0.20f; g = 0.65f; b = 0.25f; break;
                        case K.Item: r = 0.95f; g = 0.95f; b = 0.95f; break;
                        case K.Pawn: r = 0.95f; g = 0.15f; b = 0.15f; break;
                        case K.Portal: r = 0.85f; g = 0.15f; b = 0.85f; break;
                    }
                    int py0 = (h - 1 - cz) * k; // image row 0 = max z
                    for (int dy = 0; dy < k; dy++)
                        for (int dx = 0; dx < k; dx++)
                        {
                            float m = 1f;
                            if (k >= 6 && (dx == 0 || dy == 0)) m = 0.80f;                 // cell grid
                            if (cx % 10 == 0 && dx == 0) m = 0.45f;                        // 10-cell column lines
                            if (cz % 10 == 9 && dy == 0) m = 0.45f;                        // 10-cell row lines
                            int o = ((py0 + dy) * W + cx * k + dx) * 3;
                            rgb[o] = B(r * m); rgb[o + 1] = B(g * m); rgb[o + 2] = B(b * m);
                        }
                }
            string path = Path.Combine(outDir, "sl-lair.schematic.png");
            File.WriteAllBytes(path, EncodePng(rgb, W, H));
            L($"(c) schematic PNG {W}x{H} ({k}px/cell) -> {path}");
        }

        // crates=1: exercise every lair crate after the screenshot. Logs what each holds, what its
        // right-click menu offers a baseliner and a sanguophage standing beside it, and what
        // opening it leaves on the floor. The lair mod is not referenced, so its own members
        // (CanBeOpenedBy, OpenBy) are reached by name.
        static void CheckCrates(Map map)
        {
            var crates = map.listerThings.AllThings.OfType<Building_Crate>().Where(t => t.def.defName.StartsWith("SL_Lair")).ToList();
            L($"crates: {crates.Count} on the map");
            foreach (Building_Crate crate in crates)
            {
                string held = string.Join(", ", crate.GetDirectlyHeldThings().Select(t => t.LabelCap + " ($" + (t.MarketValue * t.stackCount).ToString("F0") + ")"));
                L($"crate {crate.def.defName} at {crate.Position} stuff={crate.Stuff?.defName ?? "none"} canOpen={crate.CanOpen} graphic={crate.Graphic.path} holds: {held}");
                var canBeOpenedBy = crate.GetType().GetMethod("CanBeOpenedBy");
                var openBy = crate.GetType().GetMethod("OpenBy");
                foreach (string kindName in new[] { "Colonist", "Sanguophage" })
                {
                    PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamed(kindName);
                    Pawn pawn = PawnGenerator.GeneratePawn(new PawnGenerationRequest(kind, Faction.OfPlayer, forceGenerateNewPawn: true));
                    IntVec3 at = CellFinder.StandableCellNear(crate.Position, map, 3f);
                    GenSpawn.Spawn(pawn, at, map);
                    string options = string.Join(" | ", crate.GetFloatMenuOptions(pawn).Select(o => o.Label + (o.Disabled ? " [disabled]" : "")));
                    L($"  {kindName} ({pawn.genes?.Xenotype?.defName}): allowed={canBeOpenedBy?.Invoke(crate, new object[] { pawn })} own menu: {options}");
                    if (openBy != null) openBy.Invoke(crate, new object[] { pawn });
                    L($"  after OpenBy({kindName}): hasContents={crate.HasAnyContents} graphic={crate.Graphic.path}");
                    pawn.Destroy();
                }
                if (crate.HasAnyContents)
                {
                    crate.Open();
                    L($"  after Open(): hasContents={crate.HasAnyContents} graphic={crate.Graphic.path}");
                }
            }
        }

        // books=1: exercise the library's books after the screenshot. Logs every bookcase's
        // contents, the descriptions of the lair's own books, what a baseliner and a sanguophage
        // each gain from the same reading of the sanguophage tome, and an ancient tome read to
        // pieces twice: once by calling the book's reading tick directly, and once by a colonist
        // given the real Reading job (phase 4), with that tome's count moved close to its end so
        // the wait is short. The lair mod is not referenced, so its doers are found by name.
        static Book readTome;
        static Pawn reader;
        static int readStartTick;

        static string Describe(Book b) => $"{b.def.defName} '{b.LabelNoParenthesis}' {(b.TryGetQuality(out QualityCategory q) ? q.ToString() : "-")} hp={b.HitPoints}/{b.MaxHitPoints} ${b.MarketValue:F0}";

        static float ResearchTotal() => DefDatabase<ResearchProjectDef>.AllDefs.Sum(p => Find.ResearchManager.GetProgress(p));

        static string LiveMessages()
        {
            var live = typeof(Messages).GetField("liveMessages", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) as System.Collections.IEnumerable;
            return live == null ? "(unreadable)" : string.Join(" | ", live.Cast<Message>().Select(m => m.text));
        }

        static void CheckBooks(Map map)
        {
            var cases = map.listerThings.AllThings.OfType<Building_Bookcase>().ToList();
            L($"books: {cases.Count} bookcases, {cases.Sum(c => c.HeldBooks.Count)} books, worth ${cases.SelectMany(c => c.HeldBooks).Sum(b => b.MarketValue):F0}");
            foreach (Building_Bookcase bookcase in cases)
                L($"bookcase at {bookcase.Position}: {bookcase.HeldBooks.Count}/{bookcase.MaximumBooks}: " + string.Join(" | ", bookcase.HeldBooks.Select(Describe)));
            if (cases.Count == 0) return;
            List<Book> all = cases.SelectMany(c => c.HeldBooks).ToList();
            L("tome qualities: " + string.Join(" ", all.Where(b => b.def.defName == "SL_AncientTome").GroupBy(b => b.TryGetQuality(out QualityCategory q) ? q : QualityCategory.Normal).OrderBy(g => g.Key).Select(g => $"{g.Key}={g.Count()}")));
            foreach (string defName in new[] { "SL_DeathrestSchematic", "SL_SanguophageTome", "Map", "SL_AncientTome" })
            {
                Book book = all.FirstOrDefault(b => b.def.defName == defName);
                L(book == null ? $"description {defName}: none in the library" : $"description {defName}: " + book.DescriptionDetailed.Replace("\n", " // "));
            }

            Pawn Make(string kindName)
            {
                Pawn pawn = PawnGenerator.GeneratePawn(new PawnGenerationRequest(DefDatabase<PawnKindDef>.GetNamed(kindName), Faction.OfPlayer, forceGenerateNewPawn: true));
                GenSpawn.Spawn(pawn, CellFinder.StandableCellNear(cases[0].Position, map, 4f), map);
                return pawn;
            }
            Pawn colonist = Make("Colonist");
            Pawn sanguophage = Make("Sanguophage");

            Book tome = all.FirstOrDefault(b => b.def.defName == "SL_SanguophageTome");
            BookOutcomeDoerGainSkillExp skillDoer = tome?.BookComp.GetDoer<BookOutcomeDoerGainSkillExp>();
            if (skillDoer != null)
            {
                foreach (KeyValuePair<SkillDef, float> kv in skillDoer.Values)
                    foreach (Pawn pawn in new[] { colonist, sanguophage })
                    {
                        SkillRecord skill = pawn.skills.GetSkill(kv.Key);
                        if (skill.TotallyDisabled) { L($"  {kv.Key.defName}: disabled for {pawn.kindDef.defName}"); continue; }
                        skill.Level = 0; skill.xpSinceLastLevel = 0f; skill.passion = Passion.None;
                        float speed = pawn.GetStatValue(StatDefOf.ReadingSpeed);
                        tome.OnBookReadTick(pawn, 100, 1f);
                        L($"  sanguophage tome, {kv.Key.defName} at {kv.Value}/tick: {pawn.kindDef.defName} ({pawn.genes?.Xenotype?.defName}) readingSpeed={speed:F2} learnFactor={skill.LearnRateFactor():F2} gained={skill.xpSinceLastLevel:F2} in 100 ticks, a textbook would give {kv.Value * speed * 100f * skill.LearnRateFactor():F2}");
                    }
            }

            List<Book> ancient = all.Where(b => b.def.defName == "SL_AncientTome").ToList();
            if (ancient.Count > 0)
            {
                Book direct = ancient[0];
                Building_Bookcase home = direct.ParentHolder as Building_Bookcase;
                int heldBefore = home?.HeldBooks.Count ?? -1;
                float speed = colonist.GetStatValue(StatDefOf.ReadingSpeed);
                float before = ResearchTotal();
                string what = Describe(direct);
                int calls = 0;
                while (!direct.Destroyed && calls < 1000) { direct.OnBookReadTick(colonist, 50, 1f); calls++; }
                L($"ancient tome read directly ({what}): destroyed={direct.Destroyed} after {calls * 50} ticks at readingSpeed {speed:F2} (budget reached at {calls * 50 * speed:F0}), research gained={ResearchTotal() - before:F1}, case held {heldBefore} now {home?.HeldBooks.Count}");
                L("messages: " + LiveMessages());
            }
            if (ancient.Count > 1)
            {
                readTome = ancient[1];
                object crumble = readTome.BookComp.Doers.FirstOrDefault(d => d.GetType().Name == "BookOutcomeDoer_Crumble");
                FieldInfo progress = crumble?.GetType().GetField("crumbleProgress", BindingFlags.NonPublic | BindingFlags.Instance);
                progress?.SetValue(crumble, 5000f - 300f);
                L($"ancient tome to read by job ({Describe(readTome)}): {readTome.DescriptionDetailed.Replace("\n", " // ")}");
                reader = colonist;
                sanguophage.Destroy();
                readStartTick = Find.TickManager.TicksGame;
                readTome.PawnReadNow(reader);
                // SwitchToLair paused the game for the screenshot.
                Find.TickManager.CurTimeSpeed = TimeSpeed.Superfast;
                L($"reading job ordered: curJob={reader.CurJobDef?.defName} target={reader.CurJob?.targetA}");
            }
        }

        static float CrumbleProgress()
        {
            object crumble = readTome.BookComp.Doers.FirstOrDefault(d => d.GetType().Name == "BookOutcomeDoer_Crumble");
            return (float)(crumble?.GetType().GetField("crumbleProgress", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(crumble) ?? -1f);
        }

        static void TraceRead()
        {
            L($"  read trace t+{Find.TickManager.TicksGame - readStartTick}: job={reader.CurJobDef?.defName} toil={reader.jobs?.curDriver?.CurToilString} at {reader.Position} readingSpeed={reader.GetStatValue(StatDefOf.ReadingSpeed):F2} glow={reader.Map.glowGrid.GroundGlowAt(reader.Position):F2} open={readTome.IsOpen} progress={CrumbleProgress():F0} holder={readTome.ParentHolder?.GetType().Name ?? "none"} hostilesAwake={reader.Map.mapPawns.AllPawnsSpawned.Count(p => p.HostileTo(reader) && p.Awake())}");
        }

        static void ReportRead()
        {
            L($"ancient tome read by job: destroyed={readTome.Destroyed} after {Find.TickManager.TicksGame - readStartTick} ticks; reader spawned={reader.Spawned} downed={reader.Downed} curJob={reader.CurJobDef?.defName} carrying={reader.carryTracker?.CarriedThing?.def.defName ?? "nothing"} tomeHolder={readTome.ParentHolder?.GetType().Name ?? "none"}");
            L("messages: " + LiveMessages());
        }

        static void LogStats(Map map)
        {
            var counts = new int[Ch.Length];
            for (int z = 0; z < map.Size.z; z++)
                for (int x = 0; x < map.Size.x; x++) counts[(int)Classify(map, new IntVec3(x, 0, z), out _)]++;
            L("stats: " + string.Join(" ", Enum.GetValues(typeof(K)).Cast<K>().Select(e => $"{e}={counts[(int)e]}")));
            // Flood fill of walkable cells from the player start (the exit) = is the lair connected?
            Thing exitThing = map.listerThings.AllThings.FirstOrDefault(t => t is PocketMapExit);
            IntVec3 start = exitThing != null ? exitThing.Position : map.Center;
            int walk = 0;
            foreach (IntVec3 c in map.AllCells) if (c.Walkable(map)) walk++;
            var seen = new HashSet<int>();
            var q = new Queue<IntVec3>();
            if (start.InBounds(map) && start.Walkable(map)) { q.Enqueue(start); seen.Add(map.cellIndices.CellToIndex(start)); }
            while (q.Count > 0)
            {
                IntVec3 c = q.Dequeue();
                for (int i = 0; i < 4; i++)
                {
                    IntVec3 n = c + GenAdj.CardinalDirections[i];
                    if (!n.InBounds(map) || !n.Walkable(map)) continue;
                    if (seen.Add(map.cellIndices.CellToIndex(n))) q.Enqueue(n);
                }
            }
            L($"connectivity: start={start} walkable={walk} reachableFromStart={seen.Count}");
            // Who lies in the sarcophagi and graves, and what the bookcases hold.
            L("caskets: " + string.Join(", ", map.listerThings.AllThings.OfType<Building_Casket>().GroupBy(c => c.def.defName).Select(g => $"{g.Key} x{g.Count()} ({g.Count(c => c.HasAnyContents)} occupied)")));
            foreach (Building_Casket casket in map.listerThings.AllThings.OfType<Building_Casket>())
            {
                if (casket.ContainedThing is Corpse corpse)
                    L($"burial: {casket.def.defName} at {casket.Position} paint={casket.PaintColorDef?.defName ?? "none"} holds {corpse.InnerPawn.kindDef.defName} {corpse.InnerPawn.genes?.Xenotype?.defName} chronoAge={corpse.InnerPawn.ageTracker.AgeChronologicalYears} rot={corpse.GetRotStage()}");
            }
            var bookcases = map.listerThings.AllThings.OfType<Building_Bookcase>().ToList();
            if (bookcases.Count > 0)
                L($"library: {bookcases.Count} bookcases holding " + string.Join(" | ", bookcases.SelectMany(b => b.GetDirectlyHeldThings()).Select(t => t.def.defName + " '" + t.LabelNoParenthesis + "'")));
        }

        // ---- minimal PNG writer ----------------------------------------------------------------------

        static uint[] crcTable;

        static uint Crc(byte[] type, byte[] data)
        {
            if (crcTable == null)
            {
                crcTable = new uint[256];
                for (uint n = 0; n < 256; n++)
                {
                    uint c = n;
                    for (int j = 0; j < 8; j++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                    crcTable[n] = c;
                }
            }
            uint crc = 0xFFFFFFFFu;
            foreach (byte b in type) crc = crcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
            foreach (byte b in data) crc = crcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
            return crc ^ 0xFFFFFFFFu;
        }

        static void Chunk(Stream s, string type, byte[] data)
        {
            byte[] t = Encoding.ASCII.GetBytes(type);
            WriteBE(s, (uint)data.Length);
            s.Write(t, 0, 4);
            s.Write(data, 0, data.Length);
            WriteBE(s, Crc(t, data));
        }

        static void WriteBE(Stream s, uint v)
        {
            s.WriteByte((byte)(v >> 24)); s.WriteByte((byte)(v >> 16)); s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v);
        }

        static byte[] EncodePng(byte[] rgb, int w, int h)
        {
            var ms = new MemoryStream();
            ms.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, 0, 8);
            var ihdr = new MemoryStream();
            WriteBE(ihdr, (uint)w); WriteBE(ihdr, (uint)h);
            ihdr.Write(new byte[] { 8, 2, 0, 0, 0 }, 0, 5); // 8-bit RGB
            Chunk(ms, "IHDR", ihdr.ToArray());
            var raw = new MemoryStream();
            using (var z = new ZLibStream(raw, CompressionLevel.Fastest, true))
            {
                for (int y = 0; y < h; y++)
                {
                    z.WriteByte(0); // filter: none
                    z.Write(rgb, y * w * 3, w * 3);
                }
            }
            Chunk(ms, "IDAT", raw.ToArray());
            Chunk(ms, "IEND", new byte[0]);
            return ms.ToArray();
        }
    }
}
