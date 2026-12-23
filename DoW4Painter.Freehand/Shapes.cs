using V2 = System.Numerics.Vector2;

namespace DoW4Painter.Freehand;

/// <summary>The patterns Fill with pattern lays over a zone (and the stencils of the same name).</summary>
internal enum PatternKind { Checks, DiagonalChecks, Stripes, Hazard, Harlequin }

/// <summary>A stencil: our own shape, drawn in code as closed outlines in a box from -1 to 1 (x right, y up), filled
/// with the non-zero rule (outlines are turned counter-clockwise, so overlapping ones join).</summary>
internal sealed class StencilShape
{
  public string Id = "", Name = "";
  /// <summary>Width : height of the box at stretch 1.</summary>
  public float Aspect = 1;
  /// <summary>Count changes it (tongues, stripes, squares across, teeth, blots); 0: it has no count.</summary>
  public int DefaultCount;
  public int MinCount = 1, MaxCount = 16;
  /// <summary>The pattern it fills a zone with in Fill mode; null: stamp only.</summary>
  public PatternKind? Pattern;
  public Func<int, List<V2[]>> Outline = _ => new();
  /// <summary>Flames drawn from their look (count, variation, curl, seed; Shapes.Flames): a stamp with an inner colour,
  /// and in Fill mode a band rising from the part's lower edge.</summary>
  public bool Flame;
  /// <summary>Kept for comparisons only (the dev bridge finds it; the panel's arrows skip it).</summary>
  public bool Hidden;
  /// <summary>A game decal's picture (GameDecals; which one: Stencil.DecalPattern), its count the zones it takes.</summary>
  public bool Decal;
  /// <summary>Its inner part for a second colour (the Inner colour, as the flames' core); null: one colour.</summary>
  public Func<int, List<V2[]>>? Core;
}

/// <summary>How flames look: tongues across, how much their heights vary (0 all alike .. 1 very), how much they sway
/// and hook (0 straight .. 1 curling), and the seed of their variety.</summary>
internal readonly record struct FlameLook(int Count, float Variation, float Curl, int Seed);

/// <summary>
/// The Stencil tool's shapes and Fill with pattern's patterns, drawn here from curves and polygons: flames (rising, wild,
/// hot-rod), lightning, stripes, chevrons, hazard stripes, checks, diagonal checks, harlequin diamonds, teeth, wings,
/// camo blots, heart and blood drop are ours; the Fire Lords flame is traced from the game's own Fire Lords decal
/// (Andreas, Dec 22: the fist and its handle taken out, the flame running through where the fist was). Shapes are
/// rasterised to coverage (Rasterize) at the size they show on screen; patterns are worked out per texel (Pattern).
/// </summary>
internal static class Shapes
{
  // Flames, per tongue: height (share of the box), flick (the tip's sideways hook: + right, - left, 0..1) and width
  // (relative to the others), then how deep the valley after it goes (share of the box from the bottom).
  static readonly (float H, float Flick, float W, float Valley)[] Rising = { (0.72f, 0.55f, 1.0f, 0.3f), (0.98f, 0.7f, 1.25f, 0.22f), (0.62f, -0.45f, 0.9f, 0.34f), (0.9f, 0.6f, 1.2f, 0.25f), (0.68f, 0.5f, 0.95f, 0.3f), (0.84f, -0.5f, 1.1f, 0.26f), (0.6f, 0.6f, 0.9f, 0.32f), (0.95f, 0.65f, 1.2f, 0.24f), (0.66f, -0.4f, 0.9f, 0.3f) };
  static readonly (float H, float Flick, float W, float Valley)[] Wild = { (1.0f, 0.85f, 1.3f, 0.18f), (0.6f, -0.8f, 0.8f, 0.3f), (0.92f, -0.9f, 1.25f, 0.15f), (0.55f, 0.9f, 0.8f, 0.3f), (0.97f, 0.8f, 1.3f, 0.2f), (0.62f, -0.85f, 0.8f, 0.28f), (0.88f, 0.9f, 1.2f, 0.2f) };
  static readonly (float H, float Flick, float W, float Valley)[] HotRod = { (0.78f, 0.95f, 1.0f, 0.3f), (1.0f, 1.0f, 1.15f, 0.25f), (0.6f, 0.9f, 0.9f, 0.32f), (0.9f, 1.0f, 1.1f, 0.26f), (0.7f, 0.95f, 0.95f, 0.3f), (0.96f, 1.0f, 1.1f, 0.25f), (0.58f, 0.9f, 0.9f, 0.33f), (0.86f, 1.0f, 1.05f, 0.27f), (0.68f, 0.95f, 0.95f, 0.3f) };

  internal static readonly List<StencilShape> All = new()
  {
    new() { Id = "flames", Name = "Flames", Aspect = 1.8f, DefaultCount = 4, MinCount = 1, MaxCount = 40, Flame = true, Outline = n => SpikyBox(n, 1.2f) },
    new() { Id = "decal", Name = "Game decal", Aspect = 1f, DefaultCount = 1, MinCount = 1, MaxCount = 4, Decal = true },
    new() { Id = "flame-firelords", Name = "Fire Lords flame", Aspect = 0.5465f, Outline = _ => Loops(FireLordsOuter), Core = _ => Loops(FireLordsCore) },
    // The spiky parametric flames (Dec 22 evening), for side-by-side comparisons only.
    new() { Id = "flames-spiky", Name = "Flames (spiky)", Aspect = 0.8f, DefaultCount = 4, MinCount = 1, MaxCount = 40, Hidden = true, Outline = n => SpikyBox(n, 0.8f) },
    // The first flames (Dec 22 morning), for side-by-side comparisons only.
    new() { Id = "flames-old-rising", Name = "Flames (old): rising", Aspect = 0.9f, DefaultCount = 4, MinCount = 2, MaxCount = 9, Hidden = true, Outline = n => Flames(n, Rising) },
    new() { Id = "flames-old-wild", Name = "Flames (old): wild", Aspect = 0.8f, DefaultCount = 3, MinCount = 2, MaxCount = 7, Hidden = true, Outline = n => Flames(n, Wild) },
    new() { Id = "flames-old-hotrod", Name = "Flames (old): hot-rod", Aspect = 2.2f, DefaultCount = 4, MinCount = 2, MaxCount = 9, Hidden = true, Outline = n => Turn(Flames(n, HotRod), -90) },
    new() { Id = "lightning", Name = "Lightning", Aspect = 0.5f, Outline = _ => Lightning() },
    new() { Id = "stripes", Name = "Stripes", Aspect = 1f, DefaultCount = 4, MinCount = 1, MaxCount = 12, Pattern = PatternKind.Stripes, Outline = Stripes },
    new() { Id = "chevrons", Name = "Chevrons", Aspect = 1f, DefaultCount = 3, MinCount = 1, MaxCount = 6, Outline = Chevrons },
    new() { Id = "hazard", Name = "Hazard stripes", Aspect = 1f, DefaultCount = 4, MinCount = 1, MaxCount = 12, Pattern = PatternKind.Hazard, Outline = Hazard },
    new() { Id = "checks", Name = "Checks", Aspect = 1f, DefaultCount = 4, MinCount = 2, MaxCount = 16, Pattern = PatternKind.Checks, Outline = Checks },
    new() { Id = "diagonal-checks", Name = "Diagonal checks", Aspect = 1f, DefaultCount = 4, MinCount = 2, MaxCount = 16, Pattern = PatternKind.DiagonalChecks, Outline = n => Diamonds(n, 1f) },
    new() { Id = "harlequin", Name = "Harlequin diamonds", Aspect = 1f, DefaultCount = 3, MinCount = 1, MaxCount = 12, Pattern = PatternKind.Harlequin, Outline = n => Diamonds(n, HarlequinTall) },
    new() { Id = "teeth", Name = "Teeth / dags", Aspect = 3f, DefaultCount = 6, MinCount = 2, MaxCount = 16, Outline = Teeth },
    new() { Id = "wings", Name = "Wings", Aspect = 2.2f, Outline = _ => Wings() },
    new() { Id = "camo", Name = "Camo blots", Aspect = 1.3f, DefaultCount = 7, MinCount = 1, MaxCount = 16, Outline = Camo },
    new() { Id = "heart", Name = "Heart", Aspect = 1.1f, Outline = _ => Heart() },
    new() { Id = "drop", Name = "Blood drop", Aspect = 0.68f, Outline = _ => Drop() },
  };

  /// <summary>Harlequin diamonds: this many times as tall as wide.</summary>
  internal const float HarlequinTall = 1.6f;

  internal static StencilShape? Find(string what) =>
    All.FirstOrDefault(s => s.Id.Equals(what, StringComparison.OrdinalIgnoreCase))
    ?? All.FirstOrDefault(s => s.Name.Equals(what, StringComparison.OrdinalIgnoreCase))
    ?? All.FirstOrDefault(s => s.Id.Contains(what, StringComparison.OrdinalIgnoreCase) || s.Name.Contains(what, StringComparison.OrdinalIgnoreCase));

  internal static string PatternName(PatternKind k) => k switch
  {
    PatternKind.Checks => "checks",
    PatternKind.DiagonalChecks => "diagonal checks",
    PatternKind.Stripes => "stripes",
    PatternKind.Hazard => "hazard stripes",
    _ => "harlequin diamonds",
  };

  // --- Curves ---

  static V2 P(float x, float y) => new(x, y);

  /// <summary>Outlines kept as x, y pairs in the box.</summary>
  static List<V2[]> Loops(float[][] loops) =>
    loops.Select(l => Enumerable.Range(0, l.Length / 2).Select(i => P(l[2 * i], l[2 * i + 1])).ToArray()).ToList();

  // --- The Fire Lords flame: traced from the game's Fire Lords decal (spm_firelords_emblem_fist_rg, its 123 x 254 picture)
  // with the fist filled in as flame and the handle under it cut away along an arch between the two bottom licks;
  // smoothed, traced (marching squares) and simplified. The core: the flame inset by 7 (foot) to 14 (top) of its pixels.
  // Made by scratchpad firelords-trace/trace.py (Dec 22). ---

  static readonly float[][] FireLordsOuter =
  {
    new[] { 0.2837f, 0.9952f, 0.2945f, 0.9957f, 0.3011f, 0.9941f, 0.3059f, 0.9856f, 0.2757f, 0.9508f, 0.2678f, 0.9267f, 0.2571f, 0.9087f, 0.2539f, 0.8703f, 0.2595f, 0.8366f, 0.2957f, 0.7850f, 0.3459f, 0.7441f, 0.3894f, 0.6997f, 0.4075f, 0.6685f, 0.4098f, 0.6565f, 0.4088f, 0.6444f, 0.3957f, 0.6048f, 0.3746f, 0.5772f, 0.2919f, 0.4859f, 0.2849f, 0.4607f, 0.2906f, 0.4402f, 0.3033f, 0.4288f, 0.3187f, 0.4197f, 0.3582f, 0.4099f, 0.3736f, 0.4084f, 0.4308f, 0.4199f, 0.4592f, 0.4330f, 0.4824f, 0.4474f, 0.5179f, 0.4907f, 0.5258f, 0.5279f, 0.5212f, 0.5880f, 0.5055f, 0.6144f, 0.5011f, 0.6288f, 0.5055f, 0.6333f, 0.5231f, 0.6292f, 0.5648f, 0.6070f, 0.6078f, 0.5736f, 0.6396f, 0.5291f, 0.6447f, 0.4991f, 0.6449f, 0.4571f, 0.6415f, 0.4390f, 0.6229f, 0.4054f, 0.6066f, 0.3862f, 0.5824f, 0.3610f, 0.5504f, 0.3345f, 0.5113f, 0.3093f, 0.4922f, 0.2925f, 0.4208f, 0.2420f, 0.4060f, 0.2264f, 0.3841f, 0.2096f, 0.3636f, 0.1868f, 0.3457f, 0.1411f, 0.3440f, 0.1279f, 0.3456f, 0.1123f, 0.3626f, 0.0775f, 0.3819f, 0.0559f, 0.3934f, 0.0471f, 0.4088f, 0.0400f, 0.4414f, 0.0306f, 0.4615f, 0.0292f, 0.4813f, 0.0311f, 0.5099f, 0.0399f, 0.5259f, 0.0474f, 0.5517f, 0.0715f, 0.5580f, 0.0895f, 0.5563f, 0.1183f, 0.5423f, 0.1532f, 0.5424f, 0.1772f, 0.5469f, 0.1892f, 0.5610f, 0.2072f, 0.5929f, 0.2348f, 0.6460f, 0.2625f, 0.6637f, 0.2663f, 0.6725f, 0.2638f, 0.6771f, 0.2577f, 0.6785f, 0.2096f, 0.6864f, 0.1784f, 0.7010f, 0.1568f, 0.7497f, 0.1075f, 0.7674f, 0.0703f, 0.7664f, 0.0078f, 0.7430f, -0.0330f, 0.6923f, -0.0739f, 0.6372f, -0.1111f, 0.5719f, -0.1508f, 0.5411f, -0.1760f, 0.5070f, -0.2144f, 0.5023f, -0.2252f, 0.4979f, -0.2529f, 0.5044f, -0.3009f, 0.5323f, -0.3273f, 0.5504f, -0.3369f, 0.5714f, -0.3442f, 0.5934f, -0.3473f, 0.6198f, -0.3468f, 0.6374f, -0.3435f, 0.6515f, -0.3369f, 0.6608f, -0.3261f, 0.6622f, -0.3093f, 0.6332f, -0.2589f, 0.6323f, -0.2384f, 0.6367f, -0.2264f, 0.6634f, -0.1988f, 0.7516f, -0.1478f, 0.7710f, -0.1279f, 0.7912f, -0.0923f, 0.8044f, -0.0891f, 0.8173f, -0.0931f, 0.8376f, -0.1171f, 0.8476f, -0.1375f, 0.8490f, -0.1508f, 0.8374f, -0.1832f, 0.8075f, -0.2288f, 0.8070f, -0.2541f, 0.8419f, -0.2949f, 0.8862f, -0.3309f, 0.9040f, -0.3489f, 0.9563f, -0.4102f, 0.9764f, -0.4426f, 0.9963f, -0.4991f, 0.9988f, -0.5532f, 0.9933f, -0.5964f, 0.9831f, -0.6132f, 0.9763f, -0.6408f, 0.9424f, -0.6937f, 0.8892f, -0.7550f, 0.8286f, -0.8064f, 0.7956f, -0.8280f, 0.7648f, -0.8522f, 0.6637f, -0.9079f, 0.6232f, -0.9231f, 0.5626f, -0.9506f, 0.4769f, -0.9785f, 0.4549f, -0.9827f, 0.4418f, -0.9801f, 0.3940f, -0.9315f, 0.3319f, -0.8787f, 0.2750f, -0.8390f, 0.2176f, -0.8077f, 0.1692f, -0.7877f, 0.1231f, -0.7744f, 0.0747f, -0.7663f, 0.0264f, -0.7641f, -0.0242f, -0.7685f, -0.0747f, -0.7794f, -0.1253f, -0.7969f, -0.1758f, -0.8208f, -0.2359f, -0.8583f, -0.3033f, -0.9111f, -0.3626f, -0.9676f, -0.3758f, -0.9950f, -0.3890f, -0.9988f, -0.4110f, -0.9988f, -0.4242f, -0.9954f, -0.4374f, -0.9851f, -0.4508f, -0.9784f, -0.5143f, -0.9596f, -0.5717f, -0.9387f, -0.6396f, -0.9113f, -0.6791f, -0.8919f, -0.7912f, -0.8287f, -0.8110f, -0.8123f, -0.8345f, -0.7970f, -0.8743f, -0.7634f, -0.9126f, -0.7261f, -0.9595f, -0.6673f, -0.9787f, -0.6360f, -0.9845f, -0.6168f, -0.9947f, -0.6000f, -1.0011f, -0.5508f, -0.9961f, -0.4835f, -0.9853f, -0.4655f, -0.9789f, -0.4426f, -0.9605f, -0.4126f, -0.9296f, -0.3730f, -0.8698f, -0.3129f, -0.8339f, -0.2817f, -0.8094f, -0.2649f, -0.7581f, -0.2180f, -0.7385f, -0.1964f, -0.7209f, -0.1698f, -0.7177f, -0.1568f, -0.7187f, -0.1039f, -0.7376f, -0.0751f, -0.7543f, -0.0571f, -0.7569f, -0.0474f, -0.7516f, -0.0424f, -0.7341f, -0.0411f, -0.6989f, -0.0474f, -0.6571f, -0.0607f, -0.6222f, -0.0799f, -0.6008f, -0.1027f, -0.5899f, -0.1207f, -0.5817f, -0.1459f, -0.5815f, -0.1808f, -0.5856f, -0.2084f, -0.5845f, -0.2541f, -0.5753f, -0.2745f, -0.5560f, -0.2930f, -0.5451f, -0.2975f, -0.5055f, -0.3046f, -0.4879f, -0.3047f, -0.4396f, -0.2955f, -0.4132f, -0.2799f, -0.4025f, -0.2709f, -0.3834f, -0.2444f, -0.3794f, -0.2276f, -0.3826f, -0.2000f, -0.3993f, -0.1688f, -0.4130f, -0.1544f, -0.4242f, -0.1372f, -0.4725f, -0.0909f, -0.5692f, -0.0126f, -0.6054f, 0.0270f, -0.6219f, 0.0571f, -0.6291f, 0.0811f, -0.6290f, 0.1147f, -0.6238f, 0.1423f, -0.6078f, 0.1736f, -0.5895f, 0.1976f, -0.5662f, 0.2216f, -0.5297f, 0.2467f, -0.5165f, 0.2491f, -0.5106f, 0.2456f, -0.5087f, 0.2384f, -0.5189f, 0.2036f, -0.5167f, 0.1748f, -0.5047f, 0.1435f, -0.4945f, 0.1332f, -0.4681f, 0.1183f, -0.4396f, 0.1099f, -0.4220f, 0.1075f, -0.4044f, 0.1087f, -0.3758f, 0.1160f, -0.3626f, 0.1212f, -0.3516f, 0.1284f, -0.3341f, 0.1580f, -0.3328f, 0.1676f, -0.3487f, 0.2084f, -0.3672f, 0.2384f, -0.3945f, 0.2709f, -0.4000f, 0.2915f, -0.4131f, 0.3141f, -0.4128f, 0.3441f, -0.3932f, 0.3790f, -0.3732f, 0.3994f, -0.3169f, 0.4414f, -0.2616f, 0.4763f, -0.2286f, 0.5074f, -0.2081f, 0.5339f, -0.2034f, 0.5508f, -0.2052f, 0.6372f, -0.1974f, 0.6589f, -0.1774f, 0.6817f, -0.1532f, 0.7009f, -0.1185f, 0.7189f, -0.1077f, 0.7220f, -0.0967f, 0.7220f, -0.0894f, 0.7189f, -0.0869f, 0.7141f, -0.0974f, 0.6805f, -0.0971f, 0.6625f, -0.0925f, 0.6444f, -0.0791f, 0.6249f, -0.0549f, 0.6060f, -0.0396f, 0.5994f, -0.0066f, 0.5911f, 0.0220f, 0.5889f, 0.0505f, 0.5944f, 0.0747f, 0.6035f, 0.0899f, 0.6120f, 0.1071f, 0.6264f, 0.1132f, 0.6348f, 0.1149f, 0.6733f, 0.1113f, 0.6901f, 0.0828f, 0.7345f, 0.0761f, 0.7574f, 0.0661f, 0.7742f, 0.0649f, 0.8210f, 0.0677f, 0.8342f, 0.1023f, 0.8907f, 0.1760f, 0.9508f, 0.2132f, 0.9714f, 0.2637f, 0.9905f },
  };
  static readonly float[][] FireLordsCore =
  {
    new[] { 0.0033f, 0.4715f, 0.0418f, 0.4709f, 0.0549f, 0.4680f, 0.0637f, 0.4637f, 0.0715f, 0.4547f, 0.0776f, 0.4306f, 0.0872f, 0.4102f, 0.1133f, 0.3790f, 0.1644f, 0.3429f, 0.1912f, 0.3302f, 0.2321f, 0.3153f, 0.2424f, 0.3069f, 0.2388f, 0.2937f, 0.2024f, 0.2589f, 0.1760f, 0.2252f, 0.1527f, 0.1556f, 0.1530f, 0.1159f, 0.1565f, 0.0967f, 0.1912f, 0.0357f, 0.2301f, -0.0030f, 0.2814f, -0.0330f, 0.3077f, -0.0434f, 0.3538f, -0.0571f, 0.4220f, -0.0701f, 0.4342f, -0.0775f, 0.4311f, -0.0883f, 0.3890f, -0.1255f, 0.3628f, -0.1556f, 0.3445f, -0.1796f, 0.3354f, -0.1988f, 0.3291f, -0.2372f, 0.3315f, -0.2781f, 0.3404f, -0.3153f, 0.3524f, -0.3369f, 0.3901f, -0.3718f, 0.4264f, -0.3938f, 0.4766f, -0.4150f, 0.5253f, -0.4275f, 0.5758f, -0.4331f, 0.6374f, -0.4326f, 0.6923f, -0.4258f, 0.7538f, -0.4082f, 0.7670f, -0.4087f, 0.7780f, -0.4131f, 0.7943f, -0.4270f, 0.8094f, -0.4450f, 0.8242f, -0.4689f, 0.8434f, -0.5099f, 0.8473f, -0.5640f, 0.8332f, -0.6192f, 0.8034f, -0.6685f, 0.7688f, -0.7129f, 0.7479f, -0.7345f, 0.7099f, -0.7654f, 0.6592f, -0.8054f, 0.6405f, -0.8174f, 0.5824f, -0.8486f, 0.5121f, -0.8777f, 0.4967f, -0.8778f, 0.4839f, -0.8727f, 0.4110f, -0.8137f, 0.3574f, -0.7778f, 0.3076f, -0.7502f, 0.2505f, -0.7255f, 0.1934f, -0.7073f, 0.1341f, -0.6944f, 0.0769f, -0.6879f, 0.0110f, -0.6872f, -0.0396f, -0.6907f, -0.0989f, -0.7008f, -0.1582f, -0.7169f, -0.2154f, -0.7389f, -0.2712f, -0.7670f, -0.3231f, -0.7995f, -0.3693f, -0.8342f, -0.4296f, -0.8859f, -0.4418f, -0.8910f, -0.4549f, -0.8916f, -0.5055f, -0.8753f, -0.5672f, -0.8486f, -0.6000f, -0.8319f, -0.6761f, -0.7862f, -0.7559f, -0.7201f, -0.8047f, -0.6649f, -0.8363f, -0.6084f, -0.8476f, -0.5784f, -0.8505f, -0.5556f, -0.8452f, -0.5075f, -0.8248f, -0.4655f, -0.7937f, -0.4210f, -0.7308f, -0.3610f, -0.7121f, -0.3497f, -0.7011f, -0.3479f, -0.6901f, -0.3493f, -0.6396f, -0.3712f, -0.5956f, -0.3823f, -0.5253f, -0.3933f, -0.4967f, -0.3945f, -0.4659f, -0.3931f, -0.3868f, -0.3806f, -0.3436f, -0.3682f, -0.3187f, -0.3565f, -0.2815f, -0.3345f, -0.2517f, -0.3093f, -0.2238f, -0.2745f, -0.2135f, -0.2517f, -0.2088f, -0.2120f, -0.2128f, -0.1772f, -0.2317f, -0.1375f, -0.2580f, -0.0991f, -0.3107f, -0.0438f, -0.3436f, -0.0138f, -0.3499f, -0.0054f, -0.3507f, 0.0018f, -0.3383f, 0.0114f, -0.2703f, 0.0305f, -0.2330f, 0.0467f, -0.1956f, 0.0685f, -0.1700f, 0.0931f, -0.1413f, 0.1423f, -0.1378f, 0.1592f, -0.1380f, 0.1820f, -0.1566f, 0.2396f, -0.1965f, 0.3069f, -0.2007f, 0.3225f, -0.1991f, 0.3333f, -0.1865f, 0.3465f, -0.0866f, 0.4114f, -0.0310f, 0.4607f, -0.0154f, 0.4683f },
  };


  static IEnumerable<V2> Cubic(V2 a, V2 b, V2 c, V2 d, int n, bool first = true)
  {
    for (var i = first ? 0 : 1; i <= n; i++)
    {
      var t = i / (float)n;
      var u = 1 - t;
      yield return u * u * u * a + 3 * u * u * t * b + 3 * u * t * t * c + t * t * t * d;
    }
  }

  static V2[] Rect(float x0, float y0, float x1, float y1) => new[] { P(x0, y0), P(x1, y0), P(x1, y1), P(x0, y1) };

  /// <summary>Outlines turned by degrees (counter-clockwise) about the box's middle.</summary>
  static List<V2[]> Turn(List<V2[]> polys, float degrees)
  {
    var a = degrees * MathF.PI / 180f;
    float c = MathF.Cos(a), s = MathF.Sin(a);
    return polys.Select(poly => poly.Select(p => P(p.X * c - p.Y * s, p.X * s + p.Y * c)).ToArray()).ToList();
  }

  /// <summary>Repeatable numbers for a shape's variety (camo, flames): 0..1.</summary>
  static float Rand(int i, int seed)
  {
    unchecked
    {
      var h = (uint)(i * 374761393 + seed * 668265263 + 1013904223);
      h = (h ^ (h >> 13)) * 1274126177;
      return (h ^ (h >> 16)) / (float)uint.MaxValue;
    }
  }

  // --- Flames ---

  /// <summary>Flames rising from the bottom of the box: one outline along the tongues, each wide at its foot and
  /// bending into a pointed tip hooked to one side, with sharp valleys between them.</summary>
  static List<V2[]> Flames(int n, (float H, float Flick, float W, float Valley)[] look)
  {
    var total = 0f;
    for (var i = 0; i < n; i++)
    {
      total += look[i % look.Length].W;
    }
    var pts = new List<V2> { P(-1, -1) };
    var x = -1f;
    for (var i = 0; i < n; i++)
    {
      var (hh, flick, ww, _) = look[i % look.Length];
      var w = ww / total * 2;
      // The valleys either side, as heights in the box (the outer ones a little lower).
      var left = i == 0 ? 0.04f : look[(i - 1) % look.Length].Valley;
      var right = i == n - 1 ? 0.04f : look[i % look.Length].Valley;
      var tipY = -1 + 2 * hh * 0.99f;
      var tongue = Tongue(left * 2 / (tipY + 1), right * 2 / (tipY + 1), flick);
      foreach (var q in tongue)
      {
        pts.Add(P(x + q.X * w, -1 + q.Y * (tipY + 1)));
      }
      x += w;
    }
    pts.Add(P(1, -1));
    return new List<V2[]> { pts.ToArray() };
  }

  /// <summary>One tongue in its own box (u 0..1 across its foot, v 0..1 up to its tip), from the left valley (at height
  /// vl) over the tip to the right valley (vr); the tip hooks right for a positive flick, left for a negative one.</summary>
  static List<V2> Tongue(float vl, float vr, float flick)
  {
    if (flick < 0)
    {
      // Hooked left: the right-hooked tongue mirrored, still drawn from left to right.
      var m = Tongue(vr, vl, -flick);
      m.Reverse();
      return m.Select(q => P(1 - q.X, q.Y)).ToList();
    }
    var f = Math.Clamp(flick, 0f, 1f);
    var tip = P(0.5f + 0.42f * f, 1);
    var pts = new List<V2>();
    // Up the left: a full belly, bending over towards the tip.
    pts.AddRange(Cubic(P(0, vl), P(0.02f, vl + 0.55f * (1 - vl)), P(tip.X - 0.42f - 0.12f * f, 0.8f), tip, 18));
    // Down the right: a hollow under the hooked tip, then out over the foot into the valley.
    pts.AddRange(Cubic(tip, P(tip.X - 0.1f - 0.22f * f, 0.74f), P(1.02f, vr + 0.5f * (1 - vr)), P(1, vr), 18, false));
    return pts;
  }

  // --- Flames (Legion of the Damned style, our own drawing): a field of drips ---

  /// <summary>One drip of the background between two tongues: a finger hanging down to a round end, swaying along its
  /// spine, widening upwards on each side until it meets the next drip at the tip of the tongue between them (so the
  /// tongues end sharp and the gaps between them round).</summary>
  sealed class Drip
  {
    public V2[] P = Array.Empty<V2>();
    public float[] L = Array.Empty<float>(), R = Array.Empty<float>();
    public float X0, Y0, X1, Y1;

    public Drip Shifted(float dx) => new() { P = P.Select(q => q + new V2(dx, 0)).ToArray(), L = L, R = R, X0 = X0 + dx, X1 = X1 + dx, Y0 = Y0, Y1 = Y1 };

    public void Bound()
    {
      X0 = Y0 = float.MaxValue;
      X1 = Y1 = float.MinValue;
      for (var i = 0; i < P.Length; i++)
      {
        X0 = MathF.Min(X0, P[i].X - L[i]);
        X1 = MathF.Max(X1, P[i].X + R[i]);
        Y0 = MathF.Min(Y0, P[i].Y - MathF.Max(L[i], R[i]));
        Y1 = MathF.Max(Y1, P[i].Y);
      }
    }

    /// <summary>Distance from q to the drip's edge (negative inside it), or MaxValue when farther than cut.</summary>
    public float Distance(V2 q, float cut)
    {
      if (q.X < X0 - cut || q.X > X1 + cut || q.Y < Y0 - cut || q.Y > Y1 + cut)
      {
        return float.MaxValue;
      }
      var best = float.MaxValue;
      for (var j = 0; j + 1 < P.Length; j++)
      {
        V2 a = P[j], b = P[j + 1];
        var reach = MathF.Max(MathF.Max(L[j], L[j + 1]), MathF.Max(R[j], R[j + 1])) + cut;
        if (q.Y < MathF.Min(a.Y, b.Y) - reach || q.Y > MathF.Max(a.Y, b.Y) + reach || q.X < MathF.Min(a.X, b.X) - reach || q.X > MathF.Max(a.X, b.X) + reach)
        {
          continue;
        }
        var ab = b - a;
        var l2 = V2.Dot(ab, ab);
        var t = l2 < 1e-12f ? 0 : Math.Clamp(V2.Dot(q - a, ab) / l2, 0f, 1f);
        var off = q - (a + ab * t);
        // Its left or right half (seen up the spine): each side widens at its own rate.
        var right = ab.X * off.Y - ab.Y * off.X < 0;
        var r = right ? R[j] + (R[j + 1] - R[j]) * t : L[j] + (L[j + 1] - L[j]) * t;
        var d = off.Length() - r;
        if (d < best)
        {
          best = d;
        }
      }
      return best;
    }
  }

  static float Smooth(float a, float b, float t)
  {
    var x = Math.Clamp((t - a) / (b - a), 0f, 1f);
    return x * x * (3 - 2 * x);
  }

  /// <summary>
  /// Flames as a field over x 0..Count (one tongue apart) and y 0..tall: everything under the drips is flame, so the
  /// tongues rise from a solid foot, sway in an S with the drips beside them and end in sharp tips turned over to one
  /// side (Curl), at heights varied by Variation; the gaps between them hang down to round ends. The core: the flame
  /// inset from the drips, more so higher up (a second colour in the lower middle of each tongue). Wrap: repeats round.
  /// </summary>
  sealed class FlameField
  {
    readonly List<Drip> _drips = new();
    readonly bool _wrap;
    readonly int _n;
    readonly float _tall;

    public FlameField(FlameLook look, float tall, bool wrap)
    {
      _n = Math.Max(1, look.Count);
      _wrap = wrap;
      _tall = tall;
      var seed = look.Seed * 7919 + 17;
      var curl = Math.Clamp(look.Curl, 0f, 1f);
      var vary = Math.Clamp(look.Variation, 0f, 1f);
      // Most tongues turn over the same way (a draught).
      var lean = Rand(1, seed) < 0.5f ? -1f : 1f;
      // Each tongue's tip height (tongue j stands between drips j and j + 1).
      var tips = new float[_n];
      for (var j = 0; j < _n; j++)
      {
        tips[j] = tall * (1 - vary * (0.42f * Rand(j, seed) + 0.2f * (j % 2))) * 0.96f;
      }
      float Tip(int j) => wrap ? tips[((j % _n) + _n) % _n] : tips[Math.Clamp(j, 0, _n - 1)];
      var drips = wrap ? _n : _n + 1;
      var phase = Rand(2, seed) * MathF.PI * 2;
      // How far the tips are carried over towards lean at the top.
      var turnTop = 0.1f + 0.5f * curl;
      // In a stamp the drips' feet move against the turn, so the turned tips end inside the box.
      var squeeze = wrap ? 1f : (_n - 0.85f * turnTop) / _n;
      var shift = wrap || lean > 0 ? 0f : 0.85f * turnTop;
      const int steps = 28;
      for (var i = 0; i < drips; i++)
      {
        float r1 = Rand(i, seed + 11), r2 = Rand(i, seed + 12), r3 = Rand(i, seed + 13);
        var c = i * squeeze + shift + (wrap || (i > 0 && i < _n) ? (r1 - 0.5f) * 0.16f : 0f);
        float hl = Tip(i - 1), hr = Tip(i);
        // Its round end: below the lower tongue beside it, a little way up from the foot.
        var low = MathF.Min(hl, hr);
        var yb = MathF.Max(0.14f * tall, low * (0.3f + 0.2f * r2));
        var r0 = 0.17f + 0.07f * r3;
        var top = tall + 0.8f;
        var d = new Drip { P = new V2[steps + 1], L = new float[steps + 1], R = new float[steps + 1] };
        for (var k = 0; k <= steps; k++)
        {
          var u = k / (float)steps;
          var y = yb + (top - yb) * u;
          // The S: a slow sway along its height, the same for every drip (so the tongues sway together), then the turn
          // over towards lean near the top.
          var v = (y - yb) / MathF.Max(0.5f, tall - yb);
          var sway = (0.1f + 0.22f * curl) * MathF.Sin(MathF.PI * 1.3f * v + phase + 0.6f * r2);
          var turn = lean * turnTop * MathF.Pow(Smooth(0.3f, 1.15f, v), 1.6f);
          d.P[k] = P(c + sway + turn, y);
          float Side(float h)
          {
            var g = Math.Clamp((y - yb) / MathF.Max(0.2f, h - yb), 0f, 2f);
            // A round end, then widening evenly to half the gap at the tongue's tip, and on.
            return MathF.Min(1.1f, r0 + (0.5f - r0) * MathF.Pow(g, 1.08f));
          }
          d.L[k] = Side(hl);
          d.R[k] = Side(hr);
        }
        d.Bound();
        _drips.Add(d);
        if (wrap)
        {
          _drips.Add(d.Shifted(_n));
          _drips.Add(d.Shifted(-_n));
        }
      }
    }

    /// <summary>The field at (x, y): negative inside the flame (or its core); px: a pixel's size.</summary>
    public float At(float x, float y, bool core, float px)
    {
      var q = P(x, y);
      var inset = core ? 0.12f + 0.3f * Math.Clamp(y / _tall, 0f, 1f) : 0f;
      var cut = inset + 2 * px;
      var near = float.MaxValue;
      foreach (var d in _drips)
      {
        var dd = d.Distance(q, cut);
        if (dd < near)
        {
          near = dd;
        }
      }
      // Inside the flame: out of every drip (by the inset for the core).
      var f = near == float.MaxValue ? -cut : inset - near;
      if (!_wrap)
      {
        f = MathF.Max(f, MathF.Max(-x, x - _n));
      }
      return MathF.Max(f, -y);
    }

    /// <summary>Coverage over a w x h grid of the field's x 0..Count, y tall..0 (row 0 at the top).</summary>
    public (TextBitmap Outer, TextBitmap Core) Raster(int w, int h, bool withCore)
    {
      var o = new TextBitmap { W = w, H = h, Cov = new float[w * h], OriginX = w / 2f, OriginY = h / 2f };
      var c = withCore ? new TextBitmap { W = w, H = h, Cov = new float[w * h], OriginX = w / 2f, OriginY = h / 2f } : new TextBitmap { W = 1, H = 1, Cov = new float[1] };
      float sx = _n / (float)w, sy = _tall / h;
      var px = MathF.Max(sx, sy);
      System.Threading.Tasks.Parallel.For(0, h, row =>
      {
        var y = (h - row - 0.5f) * sy;
        for (var col = 0; col < w; col++)
        {
          var x = (col + 0.5f) * sx;
          o.Cov[row * w + col] = Math.Clamp(0.5f - At(x, y, false, px) / px, 0f, 1f);
          if (withCore)
          {
            c.Cov[row * w + col] = Math.Clamp(0.5f - At(x, y, true, px) / px, 0f, 1f);
          }
        }
      });
      return (o, c);
    }
  }

  static readonly Dictionary<string, (TextBitmap Outer, TextBitmap Core)> FlameCache = new();

  /// <summary>A flame stamp's width : height for its tongue count: the tongues about 2.2 of their widths tall (as on
  /// Legion of the Damned armour), however many there are.</summary>
  internal static float FlameAspect(int count) => Math.Clamp(Math.Max(1, count) / 2.2f, 0.6f, 4f);

  /// <summary>Flames as a stamp: Count tongues filling a w x h box, rising from its bottom; the outer flame and its core
  /// (made only when asked for).</summary>
  internal static (TextBitmap Outer, TextBitmap Core) FlameBox(FlameLook look, int w, int h, bool core = true)
  {
    var key = $"box|{look}|{w}|{h}|{core}";
    lock (FlameCache)
    {
      if (FlameCache.TryGetValue(key, out var had))
      {
        return had;
      }
    }
    var n = Math.Max(1, look.Count);
    var tall = n * h / (float)Math.Max(1, w);
    var made = new FlameField(look, tall, false).Raster(w, h, core);
    lock (FlameCache)
    {
      if (FlameCache.Count > 32)
      {
        FlameCache.Clear();
      }
      FlameCache[key] = made;
    }
    return made;
  }

  /// <summary>Flames as a band that repeats round: coverage of the outer flame and of its core over one turn (x 0..Count
  /// tongues across, pixelsPerTongue each; y from the foot up to tall tongue widths, row 0 at the top).</summary>
  internal static (TextBitmap Outer, TextBitmap Core) FlameStrip(FlameLook look, float tall, int pixelsPerTongue)
  {
    var n = Math.Max(1, look.Count);
    var w = Math.Max(8, n * pixelsPerTongue);
    var h = Math.Max(8, (int)MathF.Ceiling(tall * pixelsPerTongue));
    var k = MathF.Min(1f, MathF.Sqrt(2_000_000f / ((long)w * h)));
    w = Math.Max(8, (int)(w * k));
    h = Math.Max(8, (int)(h * k));
    return new FlameField(look, tall, true).Raster(w, h, true);
  }

  // --- Flames, spiky (Dec 22 evening; kept for comparisons) ---

  /// <summary>
  /// Flame tongues rising from y = 0, one tongue width apart (x from 0 to Count), <paramref name="tall"/> tongue widths
  /// high at the tallest: each wide at its foot, swaying in an S as it rises and narrowing to a sharp tip that hooks to
  /// one side; heights vary (Variation), with small licks between the big ones; all standing on a solid foot. Core: the
  /// inner flame of each tongue (lower and narrower, along the same sway) for a second colour. Wrap: the row repeats
  /// round (a band all round a part), the tongues at both ends running over into each other.
  /// </summary>
  static (List<V2[]> Outer, List<V2[]> Core) SpikyFlames(FlameLook look, float tall, bool wrap)
  {
    var n = Math.Max(1, look.Count);
    var outer = new List<V2[]>();
    var core = new List<V2[]>();
    var seed = look.Seed * 7919 + 17;
    var curl = Math.Clamp(look.Curl, 0f, 1f);
    var vary = Math.Clamp(look.Variation, 0f, 1f);
    // The foot: solid up to a little above the bottom (the outer flame), the core's lower.
    outer.Add(Rect(wrap ? -1 : 0, -tall, wrap ? n + 1 : n, 0.16f * tall));
    core.Add(Rect(wrap ? -1 : 0, -tall, wrap ? n + 1 : n, 0.035f * tall));
    for (var i = wrap ? -1 : 0; i <= (wrap ? n : n - 1); i++)
    {
      var k = ((i % n) + n) % n;
      float r1 = Rand(k, seed), r2 = Rand(k, seed + 1), r3 = Rand(k, seed + 2), r4 = Rand(k, seed + 3), r5 = Rand(k, seed + 4), r6 = Rand(k, seed + 5), r7 = Rand(k, seed + 6);
      // Tall and short in turn, varied more with Variation.
      var h = tall * (1 - vary * (0.42f * r1 + 0.28f * (k % 2)));
      var lean = r2 < 0.5f ? -1f : 1f;
      var x0 = i + 0.5f + (r3 - 0.5f) * 0.3f;
      if (!wrap)
      {
        // In a stamp the outer tongues stay inside the box.
        x0 = 0.18f + (x0 - 0.5f) * (n - 0.36f) / Math.Max(1, n - 1) + (n == 1 ? 0.32f : 0f);
        if (n == 1)
        {
          x0 = 0.5f;
        }
      }
      var hw = 0.62f + 0.12f * r4;
      var phase = r5 * MathF.PI * 2;
      outer.Add(SpikyTongue(x0, hw, h, h, lean, curl, phase));
      core.Add(SpikyTongue(x0, hw * 0.45f, h * 0.55f, h, lean, curl, phase));
      // A small lick between this tongue and the next, leaning the other way.
      if (vary > 0.1f && (wrap || i < n - 1))
      {
        var hs = tall * (0.22f + 0.2f * r6) * (0.5f + vary * 0.5f);
        var xs = i + 1 + (r7 - 0.5f) * 0.2f;
        if (!wrap)
        {
          xs = 0.18f + (xs - 0.5f) * (n - 0.36f) / Math.Max(1, n - 1);
        }
        outer.Add(SpikyTongue(xs, 0.26f, hs, hs, -lean, curl, phase + 2));
      }
    }
    return (outer, core);
  }

  /// <summary>One tongue: a spine from (x0, 0) up to its tip at height h, swaying in an S and hooking at the top (as a
  /// tongue <paramref name="spineH"/> high would: a core follows its tongue's sway), half as wide as hw at the foot,
  /// bulging a little low down, narrowing to a sharp tip.</summary>
  static V2[] SpikyTongue(float x0, float hw, float h, float spineH, float lean, float curl, float phase)
  {
    const int steps = 32;
    float SpineX(float y)
    {
      var t = Math.Clamp(y / spineH, 0f, 1f);
      var sway = curl * 0.5f * MathF.Sin(MathF.PI * 1.6f * t + phase) * MathF.Pow(t, 0.8f);
      var hookT = MathF.Max(0, t - 0.6f) / 0.4f;
      var hook = lean * curl * 0.85f * hookT * hookT;
      return x0 + sway + hook;
    }
    var left = new V2[steps + 1];
    var right = new V2[steps + 1];
    for (var j = 0; j <= steps; j++)
    {
      var t = j / (float)steps;
      var y = t * h;
      var x = SpineX(y);
      var dy = h / steps;
      var dx = SpineX(y + dy * 0.5f) - SpineX(y - dy * 0.5f);
      var len = MathF.Sqrt(dx * dx + dy * dy);
      var nx = dy / len;
      var ny = -dx / len;
      // Full low down, then concave sides running out into a long sharp tip (deep gaps between tongues).
      var w = hw * MathF.Pow(1 - t, 1.3f) * (1 + 0.55f * MathF.Sin(MathF.PI * 0.8f * t));
      left[j] = P(x - nx * w, y - ny * w);
      right[j] = P(x + nx * w, y + ny * w);
    }
    var pts = new List<V2>(2 * steps + 4) { P(x0 - hw, -0.05f * h) };
    pts.AddRange(left);
    for (var j = steps - 1; j >= 0; j--)
    {
      pts.Add(right[j]);
    }
    pts.Add(P(x0 + hw, -0.05f * h));
    return pts.ToArray();
  }

  /// <summary>The spiky flames as a stamp's outlines (hidden shape "flames-spiky").</summary>
  static List<V2[]> SpikyBox(int count, float aspect)
  {
    var n = Math.Max(1, count);
    var tall = n / MathF.Max(0.05f, aspect);
    var (o, _) = SpikyFlames(new FlameLook(n, 0.5f, 0.6f, 1), tall, false);
    return o.Select(poly => poly.Select(q => P(q.X / n * 2 - 1, q.Y / tall * 2 - 1)).ToArray()).ToList();
  }

  // --- Lightning ---

  static List<V2[]> Lightning() => new()
  {
    new[] { P(-0.1f, 1), P(0.75f, 1), P(0.08f, 0.16f), P(0.5f, 0.16f), P(-0.62f, -1), P(-0.06f, -0.08f), P(-0.48f, -0.08f) },
  };

  // --- Bands ---

  /// <summary>n horizontal stripes with equal gaps, the top and bottom ones painted.</summary>
  static List<V2[]> Stripes(int n)
  {
    var h = 2f / (2 * n - 1);
    var polys = new List<V2[]>();
    for (var k = 0; k < n; k++)
    {
      var top = 1 - 2 * k * h;
      polys.Add(Rect(-1, top - h, 1, top));
    }
    return polys;
  }

  /// <summary>n chevrons pointing down, stacked.</summary>
  static List<V2[]> Chevrons(int n)
  {
    const float rise = 0.8f;
    var t = (2f - rise) / (1 + 1.6f * (n - 1));
    var polys = new List<V2[]>();
    for (var k = 0; k < n; k++)
    {
      var y = -1 + k * 1.6f * t;
      polys.Add(new[] { P(0, y), P(1, y + rise), P(1, y + rise + t), P(0, y + t), P(-1, y + rise + t), P(-1, y + rise) });
    }
    return polys;
  }

  /// <summary>n diagonal bands (45 degrees, rising to the right) with equal gaps.</summary>
  static List<V2[]> Hazard(int n)
  {
    // Across the box along x + y the bands and gaps share the length 4 (from -2 to 2).
    var w = 4f / (2 * n);
    var polys = new List<V2[]>();
    for (var k = 0; k < n; k++)
    {
      var c0 = -2 + 2 * k * w;
      var c1 = c0 + w;
      polys.Add(new[] { P(c0 + 3, -3), P(c1 + 3, -3), P(c1 - 3, 3), P(c0 - 3, 3) });
    }
    return polys;
  }

  // --- Checks ---

  static List<V2[]> Checks(int n)
  {
    var s = 2f / n;
    var polys = new List<V2[]>();
    for (var j = 0; j < n; j++)
    {
      for (var i = 0; i < n; i++)
      {
        if ((i + j) % 2 == 0)
        {
          polys.Add(Rect(-1 + i * s, 1 - (j + 1) * s, -1 + (i + 1) * s, 1 - j * s));
        }
      }
    }
    return polys;
  }

  /// <summary>Diamonds n across, <paramref name="tall"/> times as tall as wide, every other one painted (diagonal
  /// checks at 1, harlequin taller).</summary>
  static List<V2[]> Diamonds(int n, float tall)
  {
    var w = 2f / n;
    var h = w * tall;
    var rows = (int)MathF.Ceiling(2f / h) + 2;
    var polys = new List<V2[]>();
    for (var j = -1; j <= rows; j++)
    {
      for (var i = -1; i <= n + 1; i++)
      {
        var cx = -1 + i * w;
        var cy = 1 - j * h;
        polys.Add(new[] { P(cx, cy - h / 2), P(cx + w / 2, cy), P(cx, cy + h / 2), P(cx - w / 2, cy) });
      }
    }
    return polys;
  }

  // --- Teeth ---

  /// <summary>A band along the top with n teeth hanging from it, their sides curving in (fangs, dags).</summary>
  static List<V2[]> Teeth(int n)
  {
    const float band = 0.45f;
    var tw = 2f / n;
    var pts = new List<V2> { P(-1, 1), P(1, 1), P(1, band) };
    for (var k = n - 1; k >= 0; k--)
    {
      var right = P(-1 + (k + 1) * tw, band);
      var tip = P(-1 + (k + 0.5f) * tw, -1);
      var left = P(-1 + k * tw, band);
      pts.AddRange(Cubic(right, P(right.X - tw * 0.08f, band - 0.7f), P(tip.X + tw * 0.12f, -0.55f), tip, 10, false));
      pts.AddRange(Cubic(tip, P(tip.X - tw * 0.12f, -0.55f), P(left.X + tw * 0.08f, band - 0.7f), left, 10, false));
    }
    return new List<V2[]> { pts.ToArray() };
  }

  // --- Wings ---

  /// <summary>A pair of spread wings: a curved shoulder over seven overlapping feathers each, longest at the top.</summary>
  static List<V2[]> Wings()
  {
    var one = new List<V2[]>();
    var root = P(0.06f, 0.02f);
    // The shoulder: from the root up to the wing's top corner and back along a curve under it.
    var shoulder = new List<V2>();
    shoulder.AddRange(Cubic(root, P(0.2f, 0.6f), P(0.55f, 1.0f), P(1.0f, 0.95f), 16));
    shoulder.AddRange(Cubic(P(1.0f, 0.95f), P(0.78f, 0.5f), P(0.42f, 0.2f), P(0.08f, -0.42f), 16, false));
    one.Add(shoulder.ToArray());
    // Feathers fanning from under the shoulder, rounded at the end, each overlapping the next.
    for (var k = 0; k < 7; k++)
    {
      var a = (24f - k * 14f) * MathF.PI / 180f;
      var len = 0.98f - k * 0.075f;
      var start = P(0.12f + k * 0.02f, 0.3f - k * 0.09f);
      var dir = P(MathF.Cos(a), MathF.Sin(a));
      var side = P(-dir.Y, dir.X);
      var end = start + dir * len;
      var w = 0.12f;
      var f = new List<V2> { start + side * w * 0.5f, start - side * w * 0.7f };
      f.AddRange(Cubic(end - side * w - dir * 0.2f, end - side * w * 0.95f + dir * 0.02f, end - side * 0.03f + dir * 0.07f, end + dir * 0.06f, 8));
      f.AddRange(Cubic(end + dir * 0.06f, end + side * w * 0.6f + dir * 0.05f, end + side * w * 1.05f, end + side * w * 0.95f - dir * 0.25f, 8, false));
      one.Add(f.ToArray());
    }
    // Into the box: x from the middle out to 1, y over its height.
    var right = one.Select(poly => poly.Select(p => P(0.03f + p.X * 0.97f / 1.1f, 0.12f + p.Y * 0.9f)).ToArray()).ToList();
    var left = right.Select(poly => poly.Select(p => P(-p.X, p.Y)).Reverse().ToArray()).ToList();
    return right.Concat(left).ToList();
  }

  // --- Camo ---

  /// <summary>n round blots of different sizes with wobbly edges, spread over the box (the same every time for a count).</summary>
  static List<V2[]> Camo(int n)
  {
    var polys = new List<V2[]>();
    for (var k = 0; k < n; k++)
    {
      var cx = -0.8f + 1.6f * Rand(k, 11);
      var cy = -0.75f + 1.5f * Rand(k, 23);
      var r = 0.16f + 0.2f * Rand(k, 37) * MathF.Min(1f, 7f / n);
      float p1 = Rand(k, 41) * 6.28f, p2 = Rand(k, 53) * 6.28f, p3 = Rand(k, 67) * 6.28f;
      var stretch = 0.75f + 0.6f * Rand(k, 71);
      var pts = new V2[56];
      for (var i = 0; i < pts.Length; i++)
      {
        var t = i * MathF.PI * 2 / pts.Length;
        var rr = r * (1 + 0.24f * MathF.Sin(2 * t + p1) + 0.14f * MathF.Sin(3 * t + p2) + 0.08f * MathF.Sin(5 * t + p3));
        pts[i] = P(cx + rr * MathF.Cos(t) * stretch, cy + rr * MathF.Sin(t) / stretch);
      }
      polys.Add(pts);
    }
    return polys;
  }

  // --- Heart, drop ---

  static List<V2[]> Heart()
  {
    var pts = new V2[96];
    for (var i = 0; i < pts.Length; i++)
    {
      var t = i * MathF.PI * 2 / pts.Length;
      var s = MathF.Sin(t);
      pts[i] = P(16 * s * s * s, 13 * MathF.Cos(t) - 5 * MathF.Cos(2 * t) - 2 * MathF.Cos(3 * t) - MathF.Cos(4 * t));
    }
    return new List<V2[]> { Fit(pts) };
  }

  /// <summary>A drop: pointed at the top, round at the bottom.</summary>
  static List<V2[]> Drop()
  {
    var pts = new V2[96];
    for (var i = 0; i < pts.Length; i++)
    {
      var t = i * MathF.PI * 2 / pts.Length;
      var s = MathF.Sin(t / 2);
      pts[i] = P(MathF.Sin(t) * MathF.Pow(MathF.Abs(s), 1.6f) * MathF.Sign(s), MathF.Cos(t));
    }
    return new List<V2[]> { Fit(pts) };
  }

  /// <summary>Points scaled into the box (-1..1 both ways), centred.</summary>
  static V2[] Fit(V2[] pts)
  {
    var min = pts.Aggregate(V2.Min);
    var max = pts.Aggregate(V2.Max);
    var mid = (min + max) / 2;
    var half = (max - min) / 2;
    return pts.Select(p => P((p.X - mid.X) / half.X, (p.Y - mid.Y) / half.Y)).ToArray();
  }

  // --- Rasterising ---

  /// <summary>The outlines as coverage on a w x h grid of screen pixels (row 0 at the top), the box -1..1 filling it:
  /// five sub-rows per pixel, exact coverage along each.</summary>
  internal static TextBitmap Rasterize(List<V2[]> polys, int w, int h)
  {
    var b = new TextBitmap { W = w, H = h, Cov = new float[w * h], OriginX = w / 2f, OriginY = h / 2f };
    // Edges in pixels (y down), with their winding.
    var edges = new List<(float X0, float Y0, float X1, float Y1, int Dir)>();
    foreach (var poly in polys)
    {
      if (poly.Length < 3)
      {
        continue;
      }
      float area = 0;
      for (var i = 0; i < poly.Length; i++)
      {
        var a = poly[i];
        var c = poly[(i + 1) % poly.Length];
        area += a.X * c.Y - c.X * a.Y;
      }
      // Counter-clockwise (in the box, y up) for every outline: overlapping ones then join under the non-zero rule.
      var pts = area < 0 ? poly.Reverse().ToArray() : poly;
      for (var i = 0; i < pts.Length; i++)
      {
        var a = pts[i];
        var c = pts[(i + 1) % pts.Length];
        float x0 = (a.X + 1) / 2 * w, y0 = (1 - a.Y) / 2 * h, x1 = (c.X + 1) / 2 * w, y1 = (1 - c.Y) / 2 * h;
        if (MathF.Abs(y1 - y0) < 1e-6f)
        {
          continue;
        }
        edges.Add(y0 < y1 ? (x0, y0, x1, y1, 1) : (x1, y1, x0, y0, -1));
      }
    }
    // Edges per pixel row.
    var rows = new List<int>?[h];
    for (var e = 0; e < edges.Count; e++)
    {
      var r0 = Math.Max(0, (int)MathF.Floor(edges[e].Y0));
      var r1 = Math.Min(h - 1, (int)MathF.Floor(edges[e].Y1));
      for (var r = r0; r <= r1; r++)
      {
        (rows[r] ??= new List<int>()).Add(e);
      }
    }
    const int sub = 5;
    var cross = new List<(float X, int Dir)>();
    for (var r = 0; r < h; r++)
    {
      var list = rows[r];
      if (list == null)
      {
        continue;
      }
      for (var s = 0; s < sub; s++)
      {
        var y = r + (s + 0.5f) / sub;
        cross.Clear();
        foreach (var e in list)
        {
          var (x0, y0, x1, y1, dir) = edges[e];
          if (y < y0 || y >= y1)
          {
            continue;
          }
          cross.Add((x0 + (x1 - x0) * (y - y0) / (y1 - y0), dir));
        }
        if (cross.Count < 2)
        {
          continue;
        }
        cross.Sort((a, c) => a.X.CompareTo(c.X));
        var wind = 0;
        float from = 0;
        foreach (var (x, dir) in cross)
        {
          var was = wind;
          wind += dir;
          if (was == 0 && wind != 0)
          {
            from = x;
          }
          else if (was != 0 && wind == 0)
          {
            Span(b.Cov, r * w, w, from, x, 1f / sub);
          }
        }
      }
    }
    for (var i = 0; i < b.Cov.Length; i++)
    {
      b.Cov[i] = MathF.Min(1f, b.Cov[i]);
    }
    return b;
  }

  /// <summary>Adds a span's share to one row: whole pixels in it, parts of the pixels at its ends.</summary>
  static void Span(float[] cov, int row, int w, float x0, float x1, float k)
  {
    x0 = Math.Clamp(x0, 0, w);
    x1 = Math.Clamp(x1, 0, w);
    if (x1 <= x0)
    {
      return;
    }
    int a = (int)MathF.Floor(x0), b = (int)MathF.Floor(x1);
    if (a == b)
    {
      cov[row + Math.Min(a, w - 1)] += (x1 - x0) * k;
      return;
    }
    cov[row + a] += (a + 1 - x0) * k;
    for (var x = a + 1; x < b; x++)
    {
      cov[row + x] += k;
    }
    if (b < w)
    {
      cov[row + b] += (x1 - b) * k;
    }
  }

  // --- Patterns per texel ---

  /// <summary>The pattern's first colour at a point (x, y in cells, already turned and shifted), 0..1, smoothed over
  /// <paramref name="fw"/> (the texel's size in cells) at the edges so it doesn't alias.</summary>
  internal static float Pattern(PatternKind k, float x, float y, float fw)
  {
    switch (k)
    {
      case PatternKind.Checks:
        return 0.5f + 0.5f * Wave(x, fw) * Wave(y, fw);
      case PatternKind.Stripes:
        return 0.5f + 0.5f * Wave(y, fw);
      case PatternKind.Hazard:
      {
        // Stripes at 45 degrees, rising to the right.
        var d = (y - x) * 0.70710678f;
        return 0.5f + 0.5f * Wave(d, fw);
      }
      case PatternKind.DiagonalChecks:
      {
        var p = (x + y) * 0.70710678f;
        var q = (x - y) * 0.70710678f;
        return 0.5f + 0.5f * Wave(p, fw) * Wave(q, fw);
      }
      default:
      {
        // Diamonds one cell wide and HarlequinTall cells high: checks in the diamonds' own diagonal coordinates.
        var p = x + y / HarlequinTall;
        var q = x - y / HarlequinTall;
        var f = fw * 1.2f;
        return 0.5f + 0.5f * Wave(p, f) * Wave(q, f);
      }
    }
  }

  /// <summary>A square wave over cells: +1 in even cells, -1 in odd ones, through 0 at the edges over one texel.</summary>
  static float Wave(float t, float fw)
  {
    var cell = MathF.Floor(t);
    var f = t - cell;
    var edge = MathF.Min(f, 1 - f);
    var sign = ((long)cell & 1) == 0 ? 1f : -1f;
    return sign * MathF.Min(1f, edge / MathF.Max(1e-4f, fw * 0.5f));
  }
}
