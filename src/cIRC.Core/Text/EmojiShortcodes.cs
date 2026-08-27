using System.Text;

namespace CIrc.Core.Text;

/// <summary>
/// Maps <c>:shortcode:</c> names to emoji and back. Used for input expansion and for
/// autocompletion in the input box.
/// </summary>
public static class EmojiShortcodes
{
    private static readonly Dictionary<string, string> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        // Faces and people
        ["grinning"] = "\U0001F600",
        ["smiley"] = "\U0001F603",
        ["smile"] = "\U0001F604",
        ["grin"] = "\U0001F601",
        ["laughing"] = "\U0001F606",
        ["sweat_smile"] = "\U0001F605",
        ["rofl"] = "\U0001F923",
        ["joy"] = "\U0001F602",
        ["slightly_smiling_face"] = "\U0001F642",
        ["upside_down_face"] = "\U0001F643",
        ["wink"] = "\U0001F609",
        ["blush"] = "\U0001F60A",
        ["innocent"] = "\U0001F607",
        ["heart_eyes"] = "\U0001F60D",
        ["kissing_heart"] = "\U0001F618",
        ["yum"] = "\U0001F60B",
        ["stuck_out_tongue"] = "\U0001F61B",
        ["stuck_out_tongue_winking_eye"] = "\U0001F61C",
        ["zany_face"] = "\U0001F92A",
        ["money_mouth_face"] = "\U0001F911",
        ["hugs"] = "\U0001F917",
        ["thinking"] = "\U0001F914",
        ["zipper_mouth_face"] = "\U0001F910",
        ["neutral_face"] = "\U0001F610",
        ["expressionless"] = "\U0001F611",
        ["no_mouth"] = "\U0001F636",
        ["smirk"] = "\U0001F60F",
        ["unamused"] = "\U0001F612",
        ["roll_eyes"] = "\U0001F644",
        ["grimacing"] = "\U0001F62C",
        ["lying_face"] = "\U0001F925",
        ["relieved"] = "\U0001F60C",
        ["pensive"] = "\U0001F614",
        ["sleepy"] = "\U0001F62A",
        ["drooling_face"] = "\U0001F924",
        ["sleeping"] = "\U0001F634",
        ["mask"] = "\U0001F637",
        ["face_with_thermometer"] = "\U0001F912",
        ["nauseated_face"] = "\U0001F922",
        ["sneezing_face"] = "\U0001F927",
        ["hot_face"] = "\U0001F975",
        ["cold_face"] = "\U0001F976",
        ["woozy_face"] = "\U0001F974",
        ["dizzy_face"] = "\U0001F635",
        ["exploding_head"] = "\U0001F92F",
        ["cowboy_hat_face"] = "\U0001F920",
        ["partying_face"] = "\U0001F973",
        ["sunglasses"] = "\U0001F60E",
        ["nerd_face"] = "\U0001F913",
        ["monocle_face"] = "\U0001F9D0",
        ["confused"] = "\U0001F615",
        ["worried"] = "\U0001F61F",
        ["slightly_frowning_face"] = "\U0001F641",
        ["open_mouth"] = "\U0001F62F",
        ["hushed"] = "\U0001F62F",
        ["astonished"] = "\U0001F632",
        ["flushed"] = "\U0001F633",
        ["pleading_face"] = "\U0001F97A",
        ["frowning"] = "\U0001F626",
        ["anguished"] = "\U0001F627",
        ["fearful"] = "\U0001F628",
        ["cold_sweat"] = "\U0001F630",
        ["cry"] = "\U0001F622",
        ["sob"] = "\U0001F62D",
        ["scream"] = "\U0001F631",
        ["confounded"] = "\U0001F616",
        ["persevere"] = "\U0001F623",
        ["disappointed"] = "\U0001F61E",
        ["sweat"] = "\U0001F613",
        ["weary"] = "\U0001F629",
        ["tired_face"] = "\U0001F62B",
        ["yawning_face"] = "\U0001F971",
        ["triumph"] = "\U0001F624",
        ["rage"] = "\U0001F621",
        ["angry"] = "\U0001F620",
        ["cursing_face"] = "\U0001F92C",
        ["smiling_imp"] = "\U0001F608",
        ["imp"] = "\U0001F47F",
        ["skull"] = "\U0001F480",
        ["skull_and_crossbones"] = "\u2620\uFE0F",
        ["poop"] = "\U0001F4A9",
        ["clown_face"] = "\U0001F921",
        ["ghost"] = "\U0001F47B",
        ["alien"] = "\U0001F47D",
        ["space_invader"] = "\U0001F47E",
        ["robot"] = "\U0001F916",
        ["smiley_cat"] = "\U0001F63A",
        ["heart_eyes_cat"] = "\U0001F63B",
        ["joy_cat"] = "\U0001F639",
        ["pouting_cat"] = "\U0001F63E",

        // Gestures and body
        ["wave"] = "\U0001F44B",
        ["raised_hand"] = "\u270B\uFE0F",
        ["vulcan_salute"] = "\U0001F596",
        ["ok_hand"] = "\U0001F44C",
        ["pinching_hand"] = "\U0001F90F",
        ["v"] = "\u270C\uFE0F",
        ["crossed_fingers"] = "\U0001F91E",
        ["metal"] = "\U0001F918",
        ["call_me_hand"] = "\U0001F919",
        ["point_left"] = "\U0001F448",
        ["point_right"] = "\U0001F449",
        ["point_up_2"] = "\U0001F446",
        ["point_down"] = "\U0001F447",
        ["+1"] = "\U0001F44D",
        ["thumbsup"] = "\U0001F44D",
        ["-1"] = "\U0001F44E",
        ["thumbsdown"] = "\U0001F44E",
        ["fist"] = "\u270A",
        ["facepunch"] = "\U0001F44A",
        ["clap"] = "\U0001F44F",
        ["raised_hands"] = "\U0001F64C",
        ["open_hands"] = "\U0001F450",
        ["palms_up_together"] = "\U0001F932",
        ["handshake"] = "\U0001F91D",
        ["pray"] = "\U0001F64F",
        ["writing_hand"] = "\u270D\uFE0F",
        ["nail_care"] = "\U0001F485",
        ["muscle"] = "\U0001F4AA",
        ["brain"] = "\U0001F9E0",
        ["eyes"] = "\U0001F440",
        ["ear"] = "\U0001F442",
        ["tongue"] = "\U0001F445",
        ["baby"] = "\U0001F476",
        ["boy"] = "\U0001F466",
        ["girl"] = "\U0001F467",
        ["man"] = "\U0001F468",
        ["woman"] = "\U0001F469",
        ["technologist"] = "\U0001F9D1\u200D\U0001F4BB",
        ["detective"] = "\U0001F575\uFE0F",
        ["ninja"] = "\U0001F977",
        ["santa"] = "\U0001F385",
        ["mage"] = "\U0001F9D9",
        ["superhero"] = "\U0001F9B8",
        ["shrug"] = "\U0001F937",
        ["facepalm"] = "\U0001F926",
        ["dancer"] = "\U0001F483",
        ["walking"] = "\U0001F6B6",
        ["running"] = "\U0001F3C3",

        // Hearts and symbols
        ["heart"] = "\u2764\uFE0F",
        ["orange_heart"] = "\U0001F9E1",
        ["yellow_heart"] = "\U0001F49B",
        ["green_heart"] = "\U0001F49A",
        ["blue_heart"] = "\U0001F499",
        ["purple_heart"] = "\U0001F49C",
        ["brown_heart"] = "\U0001F90E",
        ["black_heart"] = "\U0001F5A4",
        ["white_heart"] = "\U0001F90D",
        ["broken_heart"] = "\U0001F494",
        ["two_hearts"] = "\U0001F495",
        ["sparkling_heart"] = "\U0001F496",
        ["heartpulse"] = "\U0001F497",
        ["cupid"] = "\U0001F498",
        ["kiss"] = "\U0001F48B",
        ["100"] = "\U0001F4AF",
        ["anger"] = "\U0001F4A5",
        ["boom"] = "\U0001F4A5",
        ["dizzy"] = "\U0001F4AB",
        ["sweat_drops"] = "\U0001F4A6",
        ["dash"] = "\U0001F4A8",
        ["fire"] = "\U0001F525",
        ["sparkles"] = "\u2728",
        ["star"] = "\u2B50",
        ["star2"] = "\U0001F31F",
        ["zap"] = "\u26A1",
        ["snowflake"] = "\u2744\uFE0F",
        ["rainbow"] = "\U0001F308",
        ["sun_with_face"] = "\U0001F31E",
        ["crescent_moon"] = "\U0001F319",
        ["cloud"] = "\u2601\uFE0F",
        ["umbrella"] = "\u2614",
        ["ocean"] = "\U0001F30A",
        ["warning"] = "\u26A0\uFE0F",
        ["no_entry"] = "\u26D4",
        ["x"] = "\u274C",
        ["white_check_mark"] = "\u2705",
        ["heavy_check_mark"] = "\u2714\uFE0F",
        ["ballot_box_with_check"] = "\u2611\uFE0F",
        ["question"] = "\u2753",
        ["exclamation"] = "\u2757",
        ["bangbang"] = "\u203C\uFE0F",
        ["recycle"] = "\u267B\uFE0F",
        ["radioactive"] = "\u2622\uFE0F",
        ["biohazard"] = "\u2623\uFE0F",
        ["infinity"] = "\u267E\uFE0F",
        ["copyright"] = "\u00A9\uFE0F",
        ["registered"] = "\u00AE\uFE0F",
        ["tm"] = "\u2122\uFE0F",
        ["arrow_up"] = "\u2B06\uFE0F",
        ["arrow_down"] = "\u2B07\uFE0F",
        ["arrow_left"] = "\u2B05\uFE0F",
        ["arrow_right"] = "\u27A1\uFE0F",
        ["arrows_counterclockwise"] = "\U0001F504",
        ["heavy_plus_sign"] = "\u2795",
        ["heavy_minus_sign"] = "\u2796",
        ["heavy_division_sign"] = "\u2797",
        ["curly_loop"] = "\u27B0",

        // Animals and nature
        ["dog"] = "\U0001F436",
        ["cat"] = "\U0001F431",
        ["mouse"] = "\U0001F42D",
        ["hamster"] = "\U0001F439",
        ["rabbit"] = "\U0001F430",
        ["fox_face"] = "\U0001F98A",
        ["bear"] = "\U0001F43B",
        ["panda_face"] = "\U0001F43C",
        ["koala"] = "\U0001F428",
        ["tiger"] = "\U0001F42F",
        ["lion"] = "\U0001F981",
        ["cow"] = "\U0001F42E",
        ["pig"] = "\U0001F437",
        ["frog"] = "\U0001F438",
        ["monkey_face"] = "\U0001F435",
        ["see_no_evil"] = "\U0001F648",
        ["hear_no_evil"] = "\U0001F649",
        ["speak_no_evil"] = "\U0001F64A",
        ["chicken"] = "\U0001F414",
        ["penguin"] = "\U0001F427",
        ["bird"] = "\U0001F426",
        ["duck"] = "\U0001F986",
        ["eagle"] = "\U0001F985",
        ["owl"] = "\U0001F989",
        ["bat"] = "\U0001F987",
        ["wolf"] = "\U0001F43A",
        ["boar"] = "\U0001F417",
        ["horse"] = "\U0001F434",
        ["unicorn"] = "\U0001F984",
        ["bee"] = "\U0001F41D",
        ["bug"] = "\U0001F41B",
        ["butterfly"] = "\U0001F98B",
        ["snail"] = "\U0001F40C",
        ["spider"] = "\U0001F577\uFE0F",
        ["turtle"] = "\U0001F422",
        ["snake"] = "\U0001F40D",
        ["dragon"] = "\U0001F409",
        ["whale"] = "\U0001F433",
        ["dolphin"] = "\U0001F42C",
        ["fish"] = "\U0001F41F",
        ["octopus"] = "\U0001F419",
        ["shell"] = "\U0001F41A",
        ["crab"] = "\U0001F980",
        ["shrimp"] = "\U0001F990",
        ["seedling"] = "\U0001F331",
        ["evergreen_tree"] = "\U0001F332",
        ["palm_tree"] = "\U0001F334",
        ["cactus"] = "\U0001F335",
        ["four_leaf_clover"] = "\U0001F340",
        ["maple_leaf"] = "\U0001F341",
        ["fallen_leaf"] = "\U0001F342",
        ["mushroom"] = "\U0001F344",
        ["rose"] = "\U0001F339",
        ["sunflower"] = "\U0001F33B",
        ["tulip"] = "\U0001F337",
        ["cherry_blossom"] = "\U0001F338",

        // Food and drink
        ["apple"] = "\U0001F34E",
        ["green_apple"] = "\U0001F34F",
        ["banana"] = "\U0001F34C",
        ["watermelon"] = "\U0001F349",
        ["grapes"] = "\U0001F347",
        ["strawberry"] = "\U0001F353",
        ["cherries"] = "\U0001F352",
        ["peach"] = "\U0001F351",
        ["pineapple"] = "\U0001F34D",
        ["lemon"] = "\U0001F34B",
        ["avocado"] = "\U0001F951",
        ["tomato"] = "\U0001F345",
        ["carrot"] = "\U0001F955",
        ["corn"] = "\U0001F33D",
        ["hot_pepper"] = "\U0001F336\uFE0F",
        ["bread"] = "\U0001F35E",
        ["croissant"] = "\U0001F950",
        ["pretzel"] = "\U0001F968",
        ["cheese"] = "\U0001F9C0",
        ["hamburger"] = "\U0001F354",
        ["fries"] = "\U0001F35F",
        ["pizza"] = "\U0001F355",
        ["hotdog"] = "\U0001F32D",
        ["taco"] = "\U0001F32E",
        ["burrito"] = "\U0001F32F",
        ["popcorn"] = "\U0001F37F",
        ["sushi"] = "\U0001F363",
        ["ramen"] = "\U0001F35C",
        ["spaghetti"] = "\U0001F35D",
        ["rice"] = "\U0001F35A",
        ["curry"] = "\U0001F35B",
        ["icecream"] = "\U0001F368",
        ["doughnut"] = "\U0001F369",
        ["cookie"] = "\U0001F36A",
        ["cake"] = "\U0001F370",
        ["birthday"] = "\U0001F382",
        ["chocolate_bar"] = "\U0001F36B",
        ["candy"] = "\U0001F36C",
        ["honey_pot"] = "\U0001F36F",
        ["coffee"] = "\u2615",
        ["tea"] = "\U0001F375",
        ["beer"] = "\U0001F37A",
        ["beers"] = "\U0001F37B",
        ["wine_glass"] = "\U0001F377",
        ["cocktail"] = "\U0001F378",
        ["tropical_drink"] = "\U0001F379",
        ["champagne"] = "\U0001F37E",
        ["whisky"] = "\U0001F943",
        ["milk_glass"] = "\U0001F95B",

        // Activities, travel, objects
        ["soccer"] = "\u26BD",
        ["basketball"] = "\U0001F3C0",
        ["football"] = "\U0001F3C8",
        ["tennis"] = "\U0001F3BE",
        ["bowling"] = "\U0001F3B3",
        ["dart"] = "\U0001F3AF",
        ["8ball"] = "\U0001F3B1",
        ["video_game"] = "\U0001F3AE",
        ["game_die"] = "\U0001F3B2",
        ["chess_pawn"] = "\u265F\uFE0F",
        ["jigsaw"] = "\U0001F9E9",
        ["trophy"] = "\U0001F3C6",
        ["medal_sports"] = "\U0001F3C5",
        ["first_place_medal"] = "\U0001F947",
        ["ticket"] = "\U0001F3AB",
        ["circus_tent"] = "\U0001F3AA",
        ["performing_arts"] = "\U0001F3AD",
        ["art"] = "\U0001F3A8",
        ["musical_note"] = "\U0001F3B5",
        ["notes"] = "\U0001F3B6",
        ["microphone"] = "\U0001F3A4",
        ["headphones"] = "\U0001F3A7",
        ["guitar"] = "\U0001F3B8",
        ["drum"] = "\U0001F941",
        ["saxophone"] = "\U0001F3B7",
        ["car"] = "\U0001F697",
        ["taxi"] = "\U0001F695",
        ["bus"] = "\U0001F68C",
        ["ambulance"] = "\U0001F691",
        ["fire_engine"] = "\U0001F692",
        ["police_car"] = "\U0001F693",
        ["truck"] = "\U0001F69B",
        ["tractor"] = "\U0001F69C",
        ["bike"] = "\U0001F6B2",
        ["motorcycle"] = "\U0001F3CD\uFE0F",
        ["airplane"] = "\u2708\uFE0F",
        ["rocket"] = "\U0001F680",
        ["satellite"] = "\U0001F6F0\uFE0F",
        ["ship"] = "\U0001F6A2",
        ["sailboat"] = "\u26F5",
        ["train"] = "\U0001F686",
        ["metro"] = "\U0001F687",
        ["house"] = "\U0001F3E0",
        ["office"] = "\U0001F3E2",
        ["hospital"] = "\U0001F3E5",
        ["bank"] = "\U0001F3E6",
        ["hotel"] = "\U0001F3E8",
        ["church"] = "\u26EA",
        ["castle"] = "\U0001F3F0",
        ["earth_africa"] = "\U0001F30D",
        ["earth_americas"] = "\U0001F30E",
        ["earth_asia"] = "\U0001F30F",
        ["compass"] = "\U0001F9ED",
        ["world_map"] = "\U0001F5FA\uFE0F",
        ["computer"] = "\U0001F4BB",
        ["desktop_computer"] = "\U0001F5A5\uFE0F",
        ["keyboard"] = "\u2328\uFE0F",
        ["computer_mouse"] = "\U0001F5B1\uFE0F",
        ["printer"] = "\U0001F5A8\uFE0F",
        ["floppy_disk"] = "\U0001F4BE",
        ["cd"] = "\U0001F4BF",
        ["dvd"] = "\U0001F4C0",
        ["iphone"] = "\U0001F4F1",
        ["telephone"] = "\u260E\uFE0F",
        ["pager"] = "\U0001F4DF",
        ["fax"] = "\U0001F4E0",
        ["battery"] = "\U0001F50B",
        ["electric_plug"] = "\U0001F50C",
        ["bulb"] = "\U0001F4A1",
        ["flashlight"] = "\U0001F526",
        ["candle"] = "\U0001F56F\uFE0F",
        ["camera"] = "\U0001F4F7",
        ["video_camera"] = "\U0001F4F9",
        ["tv"] = "\U0001F4FA",
        ["radio"] = "\U0001F4FA",
        ["satellite_antenna"] = "\U0001F4E1",
        ["hourglass"] = "\u231B",
        ["watch"] = "\u231A",
        ["alarm_clock"] = "\u23F0",
        ["stopwatch"] = "\u23F1\uFE0F",
        ["bell"] = "\U0001F514",
        ["no_bell"] = "\U0001F515",
        ["mag"] = "\U0001F50D",
        ["lock"] = "\U0001F512",
        ["unlock"] = "\U0001F513",
        ["key"] = "\U0001F511",
        ["hammer"] = "\U0001F528",
        ["wrench"] = "\U0001F527",
        ["screwdriver"] = "\U0001FA9B",
        ["nut_and_bolt"] = "\U0001F529",
        ["gear"] = "\u2699\uFE0F",
        ["link"] = "\U0001F517",
        ["chains"] = "\u26D3\uFE0F",
        ["magnet"] = "\U0001F9F2",
        ["test_tube"] = "\U0001F9EA",
        ["microscope"] = "\U0001F52C",
        ["telescope"] = "\U0001F52D",
        ["pill"] = "\U0001F48A",
        ["syringe"] = "\U0001F489",
        ["bomb"] = "\U0001F4A3",
        ["gun"] = "\U0001F52B",
        ["shield"] = "\U0001F6E1\uFE0F",
        ["package"] = "\U0001F4E6",
        ["mailbox"] = "\U0001F4EB",
        ["envelope"] = "\u2709\uFE0F",
        ["email"] = "\U0001F4E7",
        ["memo"] = "\U0001F4DD",
        ["pencil2"] = "\u270F\uFE0F",
        ["book"] = "\U0001F4D5",
        ["books"] = "\U0001F4DA",
        ["notebook"] = "\U0001F4D3",
        ["newspaper"] = "\U0001F4F0",
        ["bookmark"] = "\U0001F516",
        ["label"] = "\U0001F3F7\uFE0F",
        ["moneybag"] = "\U0001F4B0",
        ["credit_card"] = "\U0001F4B3",
        ["chart_with_upwards_trend"] = "\U0001F4C8",
        ["chart_with_downwards_trend"] = "\U0001F4C9",
        ["bar_chart"] = "\U0001F4CA",
        ["clipboard"] = "\U0001F4CB",
        ["pushpin"] = "\U0001F4CC",
        ["paperclip"] = "\U0001F4CE",
        ["scissors"] = "\u2702\uFE0F",
        ["file_folder"] = "\U0001F4C1",
        ["calendar"] = "\U0001F4C5",
        ["wastebasket"] = "\U0001F5D1\uFE0F",
        ["speech_balloon"] = "\U0001F4AC",
        ["thought_balloon"] = "\U0001F4AD",
        ["loudspeaker"] = "\U0001F4E3",
        ["mega"] = "\U0001F4E2",
        ["crown"] = "\U0001F451",
        ["gem"] = "\U0001F48E",
        ["gift"] = "\U0001F381",
        ["balloon"] = "\U0001F388",
        ["tada"] = "\U0001F389",
        ["confetti_ball"] = "\U0001F38A",
        ["jack_o_lantern"] = "\U0001F383",
        ["christmas_tree"] = "\U0001F384",
        ["fireworks"] = "\U0001F386",
        ["coffin"] = "\u26B0\uFE0F",
        ["hole"] = "\U0001F573\uFE0F",
        ["flag_de"] = "\U0001F1E9\U0001F1EA",
        ["flag_at"] = "\U0001F1E6\U0001F1F9",
        ["flag_ch"] = "\U0001F1E8\U0001F1ED",
        ["flag_gb"] = "\U0001F1EC\U0001F1E7",
        ["flag_us"] = "\U0001F1FA\U0001F1F8",
        ["flag_eu"] = "\U0001F1EA\U0001F1FA",
        ["pirate_flag"] = "\U0001F3F4\u200D\u2620\uFE0F",
        ["rainbow_flag"] = "\U0001F3F3\uFE0F\u200D\U0001F308",
        ["checkered_flag"] = "\U0001F3C1",
        ["white_flag"] = "\U0001F3F3\uFE0F",
        ["triangular_flag_on_post"] = "\U0001F6A9",
    };

    private static readonly Dictionary<string, string> Reverse = BuildReverse();

    private static Dictionary<string, string> BuildReverse()
    {
        var reverse = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, emoji) in Map)
        {
            reverse.TryAdd(emoji, name);
        }

        return reverse;
    }

    public static IReadOnlyDictionary<string, string> All => Map;

    public static int Count => Map.Count;

    public static string? Get(string shortcode) =>
        Map.TryGetValue(shortcode.Trim(':'), out var emoji) ? emoji : null;

    public static string? NameOf(string emoji) =>
        Reverse.TryGetValue(emoji, out var name) ? name : null;

    /// <summary>
    /// Replaces every known <c>:shortcode:</c> in the text with the corresponding emoji.
    /// Unknown shortcodes stay untouched so that text such as <c>10:30:00</c> is unaffected.
    /// </summary>
    public static string Expand(string text)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains(':'))
        {
            return text;
        }

        var builder = new StringBuilder(text.Length);
        var index = 0;

        while (index < text.Length)
        {
            var start = text.IndexOf(':', index);
            if (start < 0)
            {
                builder.Append(text, index, text.Length - index);
                break;
            }

            var end = text.IndexOf(':', start + 1);
            if (end < 0)
            {
                builder.Append(text, index, text.Length - index);
                break;
            }

            var name = text[(start + 1)..end];
            if (name.Length > 0 && IsValidName(name) && Map.TryGetValue(name, out var emoji))
            {
                builder.Append(text, index, start - index);
                builder.Append(emoji);
                index = end + 1;
            }
            else
            {
                builder.Append(text, index, start + 1 - index);
                index = start + 1;
            }
        }

        return builder.ToString();
    }

    private static bool IsValidName(string name)
    {
        foreach (var c in name)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c is not '_' and not '+' and not '-')
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Suggestions for input completion of a partially typed shortcode.
    /// </summary>
    public static IReadOnlyList<(string Name, string Emoji)> Search(string prefix, int limit = 20)
    {
        prefix = prefix.TrimStart(':');
        var startsWith = new List<(string, string)>();
        var contains = new List<(string, string)>();

        foreach (var (name, emoji) in Map)
        {
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                startsWith.Add((name, emoji));
            }
            else if (prefix.Length > 1 && name.Contains(prefix, StringComparison.OrdinalIgnoreCase))
            {
                contains.Add((name, emoji));
            }
        }

        startsWith.Sort(static (a, b) => string.CompareOrdinal(a.Item1, b.Item1));
        contains.Sort(static (a, b) => string.CompareOrdinal(a.Item1, b.Item1));

        return [.. startsWith.Concat(contains).Take(limit)];
    }
}
