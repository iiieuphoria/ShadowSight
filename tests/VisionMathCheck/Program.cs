using System;
using ShadowSight;

var t = new Tuning();
int passed = 0;
Sight S(float ambient, float brightness, Lights lights = Lights.None, bool nvg = false, float dist = 50f) =>
    new Sight { Ambient = ambient, Brightness = brightness, Lights = lights, Nvg = nvg, Distance = dist, SinceShot = 99f, GameFlare = 1f, TypeScale = 1f };
float M(Sight s) => VisionMath.TimeMultiplier(s, t);
float D(Sight s) => VisionMath.DistanceScale(s, t);
void Check(bool ok, string what) { if (!ok) throw new Exception("FAIL: " + what); passed++; Console.WriteLine("ok   " + what); }
bool Near(float a, float b, float eps = 1e-4f) => Math.Abs(a - b) < eps;

// --- 1.x behaviour (unchanged) ---
Check(Near(M(S(1f, 1f)), 1f), "lit as expected = neutral");
Check(Near(M(S(0.5f, -1f)), 1f), "unknown brightness = neutral");
Check(M(S(1f, 0.4f)) > 1.5f, "shade at noon slows bots");
Check(M(S(0.05f, 0.6f)) < 1f, "street lamp at night speeds bots");
Check(M(S(0.05f, 0f, Lights.White)) < 0.8f, "flashlight at night gives you away");
Check(Near(M(S(0.05f, 0.05f, Lights.IrLaser)), 1f), "IR laser invisible without NVG");
Check(M(S(0.05f, 0.05f, Lights.IrLaser, nvg: true)) < 1f, "IR laser visible to NVG");
Check(M(S(1f, 0f, nvg: true)) < M(S(1f, 0f)), "NVG cancels part of the darkness");
Check(Near(M(S(1f, 0f, dist: 0f)), 1f), "no darkness bonus point blank");
Sight Shot(float ambient, float brightness, bool suppressed) { var x = S(ambient, brightness); x.SinceShot = 0.5f; x.Suppressed = suppressed; x.GameFlare = 1.75f; return x; }
float Total(Sight x) => VisionMath.TotalTimeMultiplier(x, t);
Check(Total(Shot(0.05f, 0f, false)) < 0.5f, "loud shot at night gives you away fast");
Check(Total(Shot(0.05f, 0f, true)) > 0.9f, "suppressed shot at night barely shows");
Check(Total(Shot(1f, 0.4f, true)) > 1.5f, "suppressed shot from daytime shade keeps the shade");
Check(Near(Total(Shot(1f, 1f, false)), 1f / 1.75f, 1e-3f), "loud shot in daylight = just the game's own flare");
var old = S(0.05f, 0f); old.SinceShot = 10f;
Check(Near(M(old), M(S(0.05f, 0f))), "flash wears off");
Check(M(S(1f, 0f)) <= t.MaxSlowdown + 1e-5 && M(S(0f, 1f)) >= t.MaxSpeedup - 1e-5, "bounded by max slowdown/speedup");
var boss = S(1f, 0f); boss.TypeScale = 0f;
Check(Near(M(boss), 1f), "type scale 0 = unaffected");
Check(VisionMath.Ambient(30f, false, t) == 1f && VisionMath.Ambient(120f, false, t) == t.NightAmbient, "ambient day/night");
Check(VisionMath.Ambient(30f, true, t) == t.IndoorAmbient, "indoor ambient");
Check(VisionMath.Visibility(1f, t) == 0.5f, "bar: neutral = middle");
Check(VisionMath.Visibility(t.MaxSlowdown, t) == 0f && VisionMath.Visibility(t.MaxSpeedup, t) == 1f, "bar: hidden = empty, lit = full");
Check(VisionMath.Visibility(M(S(1f, 0.4f)), t) < 0.5f && VisionMath.Visibility(M(S(0.05f, 0f, Lights.White)), t) > 0.5f, "bar: shade low, flashlight high");

// --- M1: night deep shadow ---
var field = S(0.05f, 0.06f);
Check(Math.Abs(M(field) - 1f) < 0.05f, "night: open moonlit field ~ neutral (SAIN owns night)");
var basement = S(0.025f, 0f); basement.IsInside = true;
Check(M(basement) > 1.5f, "night: pitch-black basement > 1.5x");
var dimInside = S(0.025f, 0.1f); dimInside.IsInside = true;
Check(M(dimInside) < 1.05f, "night: dim but not black interior gets no deep bonus");
var dayBlack = S(0.5f, 0.03f); dayBlack.IsInside = true;
Check(M(dayBlack) <= t.MaxSlowdown + 1e-5 && M(dayBlack) > M(S(0.5f, 0.03f)), "day: deep shadow adds indoors but stays bounded");

// --- M1: combat fade + reposition recovery ---
var shade = S(1f, 0.2f);
var engaged = shade; engaged.Engaged = true;
Check(M(engaged) < 1.2f && M(shade) > 1.8f, "engaged bot: shadow barely helps");
Check(VisionMath.Engaged(true, true, 0f, 0f, 99f, 99f, t), "engaged: currently visible");
Check(VisionMath.Engaged(false, true, 2f, 1f, 99f, 99f, t), "engaged: re-peek same spot within memory");
Check(!VisionMath.Engaged(false, true, 2f, 25f, 99f, 99f, t), "reposition > 4 m breaks the lock");
Check(!VisionMath.Engaged(false, true, 7f, 0f, 99f, 99f, t), "lock fades after combat memory");
Check(VisionMath.Engaged(false, false, 99f, 99f, 1f, 99f, t) && VisionMath.Engaged(false, false, 99f, 99f, 99f, 1f, t), "engaged: recent hits either way");
Check(!VisionMath.Engaged(false, false, 0f, 0f, 99f, 99f, t), "never seen = not engaged");

// --- M1: distance scaling + close-range floor ---
Check(D(S(1f, 1f)) == 1f, "distance: lit = full range");
Check(D(S(0.05f, 0f, Lights.White)) == 1f, "distance: exposed never extends past SAIN");
float dShade = D(S(1f, 0.2f));
Check(dShade < 0.75f && dShade >= t.MinDistanceScale, "distance: daytime shade < 0.75x, floored at min");
Check(D(S(1f, 0f)) >= t.MinDistanceScale - 1e-5, "distance: never below min scale");
var vis = S(1f, 0f); vis.Visible = true;
Check(D(vis) == 1f, "distance: no shrink while already visible");
Check(D(S(1f, 0f, dist: 2f)) > 0.9f, "distance: close-range fade");
Check(Near(VisionMath.DistanceDelta(100f, 0.5f, t), -50f), "distance delta: 100 m * 0.5");
Check(Near(VisionMath.DistanceDelta(20f, 0.5f, t), -6f), "distance delta: floored at 14 m");
Check(VisionMath.DistanceDelta(10f, 0.5f, t) == 0f, "distance delta: never extends short ranges");
t.DistanceEnabled = false; Check(D(S(1f, 0f)) == 1f, "distance: switch off"); t.DistanceEnabled = true;

// --- M1: COMET autoscale ---
var comet = shade; comet.CometActive = true;
float full = M(shade), auto = M(comet);
Check(auto < full && auto > 1f, "COMET auto: shadow damped, still > 1");
t.CometMode = CometMode.FullStack; Check(Near(M(comet), full), "COMET full stack = unchanged");
t.CometMode = CometMode.DeferShadowToComet; Check(Near(M(comet), 1f), "COMET defer: no shadow speed from us");
Check(D(comet) < 1f, "COMET defer: we still own vision distance");
var cometBush = comet; cometBush.Foliage = 1f; Check(M(cometBush) > 1f, "COMET defer: foliage still ours");
t.CometMode = CometMode.AutoScale;
Check(Near(D(comet), D(shade)), "COMET auto: distance unaffected");

// --- M1: SAIN night-light dedupe ---
var night = S(0.05f, 0.05f, Lights.White); var sainNight = night; sainNight.SainTimeMod = 1.5f;
Check(M(sainNight) > M(night) && M(sainNight) < 1f, "SAIN night light: our speedup halved, still a giveaway");
var day = S(0.5f, 0.1f, Lights.White); day.IsInside = true; var sainDay = day; sainDay.SainTimeMod = 1f;
Check(Near(M(sainDay), M(day)), "SAIN day: full flashlight exposure in dark interiors");
var flash = S(0.05f, 0f); flash.SinceShot = 0.5f; var flashSain = flash; flashSain.SainTimeMod = 1.5f;
Check(Near(M(flashSain), M(flash)), "SAIN dedupe leaves muzzle flash alone");

// --- M1: LastShotTime == 0 guard ---
Check(VisionMath.SinceShot(5f, 0f) == 999f, "never shot: no muzzle flash at raid start");
Check(Near(VisionMath.SinceShot(10f, 9f), 1f), "since shot");

// --- M1: bot classes ---
Check(VisionMath.ClassOf("bossKilla", false) == BotClass.Boss && VisionMath.ClassOf("sectantPriest", false) == BotClass.Boss, "class: bosses + priest");
Check(VisionMath.ClassOf("sectantWarrior", false) == BotClass.Follower && VisionMath.ClassOf("followerBully", false) == BotClass.Follower, "class: cultists + followers");
Check(VisionMath.ClassOf("exUsec", false) == BotClass.Raider && VisionMath.ClassOf("arenaFighterEvent", false) == BotClass.Raider && VisionMath.ClassOf("pmcBot", false) == BotClass.Raider, "class: rogues/raiders");
Check(VisionMath.ClassOf("pmcUSEC", false) == BotClass.Pmc && VisionMath.ClassOf("assault", false) == BotClass.Scav && VisionMath.ClassOf("infectedPmc", false) == BotClass.Scav, "class: pmc / scav / infected");
Check(VisionMath.ClassOf("assault", true) == BotClass.Boss, "class: IamBoss wins");

// --- M1: light combine ---
float sunNoon = VisionMath.SunWeight(0.9f, t);
Check(VisionMath.CombineLight(0.8f, 1f, false, sunNoon, 0f, 0f, false, t) >= 0.85f, "light: daylight open field >= 0.85");
float treeShade = VisionMath.CombineLight(0.6f, 1f, false, sunNoon * t.ShadeFraction, 0f, 0f, false, t);
Check(treeShade < 0.35f && M(S(1f, treeShade)) > 1.6f, "light: tree shade at noon reads dark, > 1.6x");
Check(VisionMath.CombineLight(0.2f, 0.5f, true, 0f, 0f, 0f, true, t) <= t.DarkZoneCap, "light: dark zone caps probe");
Check(VisionMath.CombineLight(0.2f, 0.5f, true, 0f, 0f, 0.5f, true, t) > t.DarkZoneCap, "light: a lamp in a dark zone still counts");
Check(Near(VisionMath.CombineLight(-1f, 0.5f, true, 0f, 0f, 0f, false, t), 0.5f), "light: no probe data = expected ambient (neutral)");
Check(VisionMath.SunWeight(0.01f, t) == 0f && VisionMath.SunWeight(1f, t) == t.SunStrength, "sun weight: set vs noon");
float nightOpen = VisionMath.CombineLight(0f, 0.05f, false, 0f, t.MoonStrength, 0f, false, t);
Check(Math.Abs(M(S(0.05f, nightOpen)) - 1f) < 0.05f, "light: moonlit field stays ~ neutral");

// --- M1: foliage smoothing ---
var fs = new FoliageSmoother();
Check(Near(fs.Update(0.6f, 10f, false, t), 0.6f), "foliage: raw passes through");
Check(Near(fs.Update(0f, 11f, false, t), 0.6f), "foliage: held across EFT's 1 s reset");
Check(fs.Update(0f, 11.45f, false, t) < 0.6f && fs.Update(0f, 11.45f, false, t) > 0f, "foliage: then decays");
Check(fs.Update(0f, 12f, false, t) == 0f, "foliage: gone after hold + decay");
fs.Update(0.6f, 20f, false, t);
Check(fs.Update(0f, 20.2f, true, t) == 0f, "foliage: moving away clears at once");

// --- M2: motion contrast ---
var stillShade = S(1f, 0.2f);
var sprintShade = stillShade; sprintShade.Moving = 1f;
var walkShade = stillShade; walkShade.Moving = 1f - VisionMath.StillnessTarget(1.5f);
Check(M(stillShade) > M(walkShade) && M(walkShade) > M(sprintShade) && M(sprintShade) > 1f, "motion: still > walk > sprint, sprint keeps a little");
Check(D(sprintShade) > D(stillShade), "motion: sprinting also restores vision range");
var sprintLit = S(0.05f, 0f, Lights.White); sprintLit.Moving = 1f;
Check(Near(M(sprintLit), M(S(0.05f, 0f, Lights.White))), "motion: exposure (flashlight) is not reduced by moving");
Check(VisionMath.StillnessTarget(0f) == 1f && Near(VisionMath.StillnessTarget(1.5f), 0.45f) && VisionMath.StillnessTarget(4f) == 0f, "stillness targets: still / walk / sprint");
Check(VisionMath.StepStillness(1f, 0f, 0.25f) == 0f, "stillness: drops within ~0.2 s");
Check(VisionMath.StepStillness(0f, 1f, 0.4f) < 0.6f && Near(VisionMath.StepStillness(0f, 1f, 0.8f), 1f), "stillness: settles over ~0.8 s");

// --- M2: grass ---
Sight Grass(float g, float dist) { var x = S(1f, 1f, dist: dist); x.Grass = g; x.OnTerrain = true; return x; }
float proneGrass = VisionMath.GrassCover(3, true, false, true, t), lowGrass = VisionMath.GrassCover(3, false, true, true, t);
Check(proneGrass == t.GrassStealth && Near(lowGrass, t.GrassStealth * 0.45f) && VisionMath.GrassCover(3, false, false, true, t) == 0f, "grass: prone > low crouch > standing (none)");
Check(VisionMath.GrassCover(0, true, false, true, t) == t.ProneTerrainGrassStealth && VisionMath.GrassCover(0, true, false, false, t) == 0f, "grass: prone-on-terrain fallback only on terrain");
Check(M(Grass(proneGrass, 40f)) > 1.5f, "grass: prone in grass at 40 m conceals");
Check(M(Grass(proneGrass, 7.5f)) < M(Grass(proneGrass, 40f)) && Near(M(Grass(proneGrass, 0.01f)), 1f, 0.01f), "grass: fades close up");
var snowGrass = Grass(proneGrass, 40f); snowGrass.Winter = true;
Check(Near(M(snowGrass), 1f), "grass: no grass bonus on winter snow");
var snowGrassCamo = snowGrass; snowGrassCamo.Camo.Winter = 1f;
Check(M(snowGrassCamo) > 1.5f, "grass: winter camo restores it on snow");
Check(VisionMath.BushCover(0f) == 0f && Near(VisionMath.BushCover(0.9f), 0.36f) && VisionMath.BushCover(3f) == 1f, "bush cover: none / one bush edge / among bushes");

// --- M2: camo ---
Sight Camo(CamoProfile c, float amb, float b, bool inside, float dist = 50f, bool terrain = false, bool winter = false, float foliageX = 0f)
{ var x = S(amb, b, dist: dist); x.Camo = c; x.IsInside = inside; x.OnTerrain = terrain; x.Winter = winter; x.Foliage = foliageX; return x; }
var woodland = new CamoProfile { Woodland = 1f }; var darkKit = new CamoProfile { Darkness = 1f };
var snowKit = new CamoProfile { Winter = 1f }; var untar = new CamoProfile { HighVis = 1f };
Check(M(Camo(woodland, 1f, 1f, false, terrain: true)) > 1.2f, "camo: woodland in the woods conceals");
Check(M(Camo(darkKit, 0.5f, 0.15f, true)) > M(Camo(default, 0.5f, 0.15f, true)), "camo: dark kit in a dark interior");
Check(M(Camo(snowKit, 1f, 1f, false, terrain: true, winter: true)) > 1.2f, "camo: winter kit on snow");
Check(M(Camo(darkKit, 1f, 1f, false, terrain: true, winter: true)) < 1f, "camo: dark kit on open snow stands out");
Check(M(Camo(untar, 1f, 1f, false, terrain: true)) < 1f && M(Camo(untar, 1f, 1f, true)) < 1f, "camo: UNTAR/Pilgrim stand out anywhere");
Check(Near(M(Camo(woodland, 1f, 1f, false, dist: 10f, terrain: true)), 1f), "camo: nothing under 12 m");
Check(VisionMath.CamoFade(23.5f, t) > 0.4f && VisionMath.CamoFade(23.5f, t) < 0.6f && VisionMath.CamoFade(40f, t) == 1f, "camo: ramps 12 -> 35 m");
Check(CamoClassifier.FromName("Ops-Core FAST MT helmet (Black)").Darkness == 1f, "camo name: black helmet = dark");
Check(CamoClassifier.FromName("5.11 Tactical Rush 72 backpack (Olive)").Woodland == 1f && CamoClassifier.FromName("CPC MOD.2 plate carrier (OD)").Woodland == 1f, "camo name: olive / OD");
Check(CamoClassifier.FromName("Body armor standard").Woodland == 0f && CamoClassifier.FromName("Shredded vest").HighVis == 0f, "camo name: short words need whole-word match");
Check(CamoClassifier.FromName("Pilgrim tourist backpack").HighVis == 1f && CamoClassifier.FromName("Arctic snow suit").Winter == 1f, "camo name: pilgrim high-vis, arctic winter");
Check(CamoClassifier.FromName("Coyote Tan rig").Urban == 1f && CamoClassifier.FromName("MultiCam Arid").Urban == 1f, "camo name: coyote/tan/arid = urban");
Check(!CamoClassifier.FromColor(1f, 1f, 1f, out _) && !CamoClassifier.FromColor(0.8f, 0.8f, 0.8f, out _), "camo color: white/grey tint = texture-driven, use name");
CamoClassifier.FromColor(0.1f, 0.1f, 0.1f, out var cBlack); CamoClassifier.FromColor(0.30f, 0.38f, 0.22f, out var cOlive);
CamoClassifier.FromColor(0.1f, 0.3f, 0.9f, out var cBlue); CamoClassifier.FromColor(0.86f, 0.92f, 1f, out var cSnow);
Check(cBlack.Darkness == 1f && cOlive.Woodland == 1f && cBlue.HighVis == 1f && cSnow.Winter == 1f, "camo color: black / olive / UNTAR blue / white");
Check(new CamoProfile { Woodland = 0.6f, Urban = 0.2f }.Dominant() == "Woodland" && default(CamoProfile).Dominant() == "None", "camo: dominant label");

// --- M2: inconspicuous cover ---
Sight Cover(float enclosure, float pose, bool prone = false) { var x = S(1f, 1f); x.Enclosure = enclosure; x.PoseLevel = pose; x.Prone = prone; return x; }
Check(M(Cover(0.8f, 0f)) > M(Cover(0.35f, 1f)) && M(Cover(0.35f, 1f)) > M(Cover(0f, 1f)) && Near(M(Cover(0f, 1f)), 1f), "cover: crouched in a corner > standing at a wall > open field");
Check(M(Cover(0.8f, 1f, prone: true)) >= M(Cover(0.8f, 0f)), "cover: prone counts as low");

// --- M2: silhouette ---
Check(VisionMath.Silhouette(false, 1f, 0.2f, false) >= 0.4f, "silhouette: dark doorway with bright sky behind");
Check(VisionMath.Silhouette(true, 0.25f, 0.2f, false) == 0f, "silhouette: dark wall backing = none");
Check(VisionMath.Silhouette(true, 0.9f, 0.2f, false) >= 0.35f && VisionMath.Silhouette(true, 0.9f, 0.2f, false) <= 0.5f, "silhouette: bright wall behind = mild");
Check(VisionMath.Silhouette(false, 1f, 0.2f, true) == 0f, "silhouette: looking down into the ground = none");
var backlit = S(1f, 0.2f); backlit.Silhouette = 0.8f;
Check(M(backlit) < M(S(1f, 0.2f)) - 0.5f, "silhouette: cancels most shadow stealth");
var backlitBush = backlit; backlitBush.Foliage = 1f;
Check(M(backlitBush) > M(backlit), "silhouette: leaves foliage cover alone");

// --- M2: combined clamping (no immortal stealth) ---
var all = S(1f, 0f, dist: 80f);
all.IsInside = false; all.Foliage = 1f; all.Grass = 1f; all.OnTerrain = true; all.Enclosure = 1f; all.Prone = true;
all.Camo = new CamoProfile { Woodland = 1f, Darkness = 1f }; all.NoBackpack = true;
Check(M(all) <= t.MaxSlowdown + 1e-4f, "clamp: everything stacked <= max slowdown");
Check(D(all) >= t.MinDistanceScale - 1e-5f, "clamp: everything stacked >= min distance scale");
Check(Near(VisionMath.DistanceDelta(30f, D(all), t), Math.Max(t.MinVisionDistance, 30f * D(all)) - 30f), "clamp: distance floor holds with everything stacked");
var allEngaged = all; allEngaged.Engaged = true;
Check(M(allEngaged) < 1.5f, "clamp: engaged bot still sees through stacked stealth");
var allNight = all; allNight.Ambient = 0.05f;
var allLit = allNight; allLit.Lights = Lights.White; allLit.SinceShot = 0.2f;
Check(M(allLit) < M(allNight) - 0.8f, "clamp: at night, flashlight + muzzle flash from full cover still gives you away");
var allNvg = all; allNvg.Thermal = true;
Check(M(allNvg) < 1.3f, "clamp: thermal sees through stacked stealth");
var worst = S(0.05f, 1f, Lights.White, nvg: true); worst.Camo = untar; worst.SinceShot = 0.1f;
Check(M(worst) >= t.MaxSpeedup - 1e-4f, "clamp: worst exposure >= max speedup");

// --- HUD factor icons ---
Check(VisionMath.ActiveFactors(S(1f, 1f), t) == VisibilityFactors.None, "factors: neutral daylight = none");
Check((VisionMath.ActiveFactors(S(1f, 0.3f), t) & VisibilityFactors.Shadow) != 0, "factors: shade sets Shadow");
Check((VisionMath.ActiveFactors(S(0.05f, 0.6f), t) & VisibilityFactors.LitUp) != 0, "factors: lamp at night sets LitUp");
var fBush = S(1f, 1f); fBush.Foliage = 0.6f; fBush.Moving = 0.5f;
var fBushRes = VisionMath.ActiveFactors(fBush, t);
Check((fBushRes & (VisibilityFactors.Foliage | VisibilityFactors.Moving)) == (VisibilityFactors.Foliage | VisibilityFactors.Moving), "factors: bush + moving sets Foliage and Moving");
var fOpenMove = S(1f, 1f); fOpenMove.Moving = 1f;
Check((VisionMath.ActiveFactors(fOpenMove, t) & VisibilityFactors.Moving) == 0, "factors: moving in open without concealment does not show Moving");
var fIr = S(0.05f, 0.05f, Lights.IrLaser);
Check((VisionMath.ActiveFactors(fIr, t) & (VisibilityFactors.TacticalLight | VisibilityFactors.IrOnly)) == (VisibilityFactors.TacticalLight | VisibilityFactors.IrOnly), "factors: IR laser sets TacticalLight + IrOnly");
var fWhite = S(0.05f, 0.05f, Lights.White);
Check((VisionMath.ActiveFactors(fWhite, t) & VisibilityFactors.TacticalLight) != 0 && (VisionMath.ActiveFactors(fWhite, t) & VisibilityFactors.IrOnly) == 0, "factors: white light clears IrOnly");
Check((VisionMath.ActiveFactors(Shot(0.05f, 0f, false), t) & VisibilityFactors.MuzzleFlash) != 0, "factors: loud shot sets MuzzleFlash");
Check((VisionMath.ActiveFactors(Shot(1f, 1f, true), t) & VisibilityFactors.MuzzleFlash) == 0, "factors: suppressed shot in daylight does not set MuzzleFlash");
var fCamoBad = S(1f, 1f); fCamoBad.Camo = untar;
Check((VisionMath.ActiveFactors(fCamoBad, t) & VisibilityFactors.CamoMismatch) != 0, "factors: UNTAR sets CamoMismatch");
var fCamoGood = S(1f, 0.1f); fCamoGood.Camo = new CamoProfile { Darkness = 1f };
Check((VisionMath.ActiveFactors(fCamoGood, t) & VisibilityFactors.CamoMatch) != 0, "factors: dark kit in dark sets CamoMatch");

Console.WriteLine($"all {passed} checks passed");
