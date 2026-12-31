using UnityEngine;

/// <summary>The text about a world in the setup menu: its climate, its land, its animals, its water, its riches and its people.</summary>
public static class MapTypeDescriptionGenerator
{
    // One row per climate, one column per kind of moisture, in the order of MapTypeNameGenerator.
    private static readonly string[][] moods =
    {
        // Frozen
        new[]
        {
            "Bare rock and blue ice lie open to the wind, too cold and too dry even for snow. The nearest water is wherever someone has lit a fire.",
            "The ground is frozen deeper than anyone has dug, and what snow there is blows about like sand. Lichen counts as greenery here.",
            "Thin snow covers stony tundra for most of the year. A few weeks of summer bring moss, gnats and mud, then everything freezes again.",
            "Ice reaches down from both poles and squeezes life into a belt of tundra along the equator. Each winter the sea freezes a little further out.",
            "Heavy snow feeds glaciers that creep down every valley and break off into the sea. Between them the ground is soft, mossy and full of meltwater.",
            "Snow falls in every season and buries whole forests up to their tops. Spring floods rearrange the lowlands before the frost comes back.",
            "One blizzard follows another, and drifts as high as hills move across the land. In the short gaps between storms the whole world drips."
        },
        // Cold
        new[]
        {
            "Cold wind has stripped this land to gravel and stone. Nothing grows taller than a hand, and the rivers run only while the last snow melts.",
            "Pale grass and frozen ground stretch between distant hills. Rain is rare, winters are long, and herds walk for days between drinking places.",
            "Short grass and dark clumps of spruce share the land between long winters. The streams are clear and shallow, and most freeze by autumn.",
            "Dark forests, cold rivers and long winters shape this northern wilderness. Summer is short, bright and busy.",
            "Spruce and birch stand close together in deep moss, and a lake lies behind almost every ridge. Berries are plentiful for the few weeks they last.",
            "Snow piles up on the firs all winter and turns to fog and bog in spring. Solid ground is worth remembering.",
            "Sleet comes in off the sea for months at a time. The forests are black with water, and half the valleys stay flooded until they freeze."
        },
        // Cool
        new[]
        {
            "Grey stone, dry heather and a wind that never quite stops. The cool summers hide how little rain falls here, until the streams give out.",
            "Thorny gorse and thin grass cover the hills, and dust blows off the bare slopes. The air is cool enough that people forget to look for water.",
            "Open heath rolls away under quick clouds, purple in late summer. Pines grow wherever a hollow holds enough rain.",
            "Pine woods, cold lakes and green hills lie under a mild sun. The winters bite, but they end.",
            "Moss covers stones, stumps and anything else that keeps still. Rain falls gently and often, and the streams are full of fish.",
            "Mist lies in the valleys until noon on most days, and the woods drip long after the rain has passed. Ferns grow shoulder high.",
            "Grey storms roll in from the sea one after another, and the land has given up trying to dry. Rivers change their beds every few years."
        },
        // Temperate
        new[]
        {
            "The summers are long and cloudless, and the grass is straw by the end of spring. Old riverbeds show how much water there used to be.",
            "Dusty plains and dry oak scrub lie under a mild sky. Every spring is known, named and worth fighting over.",
            "Open grassland runs to the horizon, broken by lines of trees along the rivers. Rain comes often enough to keep it green into summer.",
            "Seasonal forests, meadows, and river valleys spread across a living temperate land. Steady rain feeds clear streams and open pasture.",
            "Deep woods and tall meadows soak up regular rain. The soil is dark, the streams are full, and autumn is heavy with nuts and fruit.",
            "It rains here more days than not. Oak and beech grow enormous, the lowlands are marsh, and the paths keep to the ridges.",
            "Storms cross the land all year, and the forest is so thick that the rivers are the only open road. Fallen trees turn to moss within a season."
        },
        // Warm
        new[]
        {
            "A white sun has bleached the grass, the bones and the rocks to the same color. Rain is something the old people talk about.",
            "Thornbush and red dust cover the plains, and the few trees stand far apart. Animals and people share the same shrinking waterholes.",
            "Yellow grassland dotted with flat-topped trees stretches under wide skies. One rainy season a year has to last.",
            "Warm grasslands, open woods, and sunlit waterholes stretch beneath wide skies. In most years the rains come on time.",
            "Fig trees, tall grass and slow brown rivers fill the lowlands. Almost anything dropped on the ground here takes root.",
            "Broad-leaved forest covers everything the rivers do not. It rains each afternoon, and an hour later the heat is back.",
            "For half the year the rain does not stop, and the lowlands become one shallow lake. The other half is spent growing everything back."
        },
        // Hot
        new[]
        {
            "Sand and bare rock run from coast to coast. The heat sets in an hour after sunrise, and the wells are a day's walk apart at best.",
            "Salt flats, gravel and dry riverbeds shimmer in the heat. Life keeps to the shade and moves at night.",
            "Dry heat, scrub, and hard earth define a land where water draws every living thing. A little rain falls, and by the next day it is gone.",
            "Hot plains lie between green pockets where water reaches the surface. People, herds and hunters all travel from one to the next.",
            "Palms and thick forest crowd the rivers, with hot grassland behind them. The air is heavy long before the rain arrives.",
            "Jungle covers the lowlands and climbs the hills until it runs out of soil. Sunlight reaches the ground only where a giant has fallen.",
            "Heat and endless rain keep the whole land steaming. Rivers spill into the forest for months, and fish swim between the trees."
        },
        // Scorching. The last two are the lava worlds.
        new[]
        {
            "The sun has killed everything that could not hide from it. What is left is ash-grey dust, cracked rock and very old bones.",
            "Black gravel and dead valleys stretch under a white sky. Whatever still lives here has learned to do without.",
            "Grass fires run for weeks across these plains, and the scrub that grows back feeds the next one. Smoke is part of the weather.",
            "The air shakes over the plains all day, and half of the lakes on the horizon are not there. The real ones are as warm as blood.",
            "Hot springs, sulfur pools and smoldering ground mark a land heated from below as well as from above. Green things grow in the steam.",
            "Ash, heat, and broken stone mark a violent land where the ground itself feels restless. Rivers of lava light the clouds from below.",
            "The seas here are fire, and the red sky never goes fully dark. Something has taken root in the burnt soil, and it is no plant."
        }
    };

    private static readonly string[] lands =
    {
        "Chains of volcanic islands rise from deep water, the young ones steep, the old ones worn almost flat.",
        "Large islands and countless small ones crowd into shallow seas, with narrow straits between them.",
        "Several continents lie between open oceans, each with its own coasts, ranges, and river basins.",
        "A few great continents hold nearly all of the land, and their interiors lie weeks away from any coast.",
        "There is one single landmass, and every people in the world can reach every other on foot.",
        "Land outweighs the sea here, and the oceans are little more than large lakes between the continents."
    };

    private static readonly string[] reliefs =
    {
        "Flat, open ground leaves every movement visible beneath the wide sky.",
        "Gentle rises and shallow vales soften the land without ever closing off the horizon.",
        "Ridges and hill paths offer shelter, lookout points, and hidden crossings.",
        "High peaks and narrow passes divide the wilderness into hard, isolated places.",
        "Sheer rock walls tower over everything, leaving only a few passes between deep, sheltered valleys."
    };

    private static readonly string[] waterways =
    {
        "Waterways are sparse, with few rivers and lakes to guide travel and settlement.",
        "Rivers and lakes offer familiar paths for peoples and game.",
        "Abundant rivers and lakes carve many routes through the land, shaping camps and migrations."
    };

    private static readonly string[] resources =
    {
        "Good stone, salt, and ore are hard to find, and peoples have gone to war over a single quarry.",
        "Stone, salt, and ore turn up often enough for those who look.",
        "The ground is generous with stone, salt, and ore, and few camps lie far from something worth digging for.",
        "Few lands are this rich. Ore lies open on the surface, and something worth taking waits a short walk from almost any camp."
    };

    public static string GetDescription(int climate, int moisture, int landType, int elevation, int aiCivCount, int cityStateCount,
        int tribeCount, int animalPrevalence, int waterwaysPreset, int resourcesPreset)
    {
        return string.Join(" ", Pick(moods[Mathf.Clamp(climate, 0, moods.Length - 1)], moisture), Pick(lands, landType), Pick(reliefs, elevation),
            Wildlife(animalPrevalence), Pick(waterways, waterwaysPreset), Pick(resources, resourcesPreset), Peoples(aiCivCount + 1, cityStateCount, tribeCount));
    }

    private static string Pick(string[] texts, int index) => texts[Mathf.Clamp(index, 0, texts.Length - 1)];

    private static string Wildlife(int animalPrevalence) => animalPrevalence switch
    {
        <= 0 => "The wild places are strangely quiet.",
        1 or 2 => "Only scattered tracks mark the passage of wary animals.",
        3 => "Herds, birds, predators, and smaller creatures move through the land in steady numbers.",
        4 => "Animal trails are common, and the land stirs with herds, birds, and hunters.",
        _ => "The wilderness is crowded with life, from great herds to the predators that follow them through the dark."
    };

    private static string Peoples(int peoples, int cityStates, int tribes)
    {
        string text = peoples <= 2
            ? "Only a few scattered peoples move through this wide land, leaving most of it to beasts and weather."
            : peoples <= 5
                ? "Several peoples already live here, their fires appearing wherever shelter is found."
                : "Many peoples share this land from the beginning, and their trails and hunting grounds already cross.";

        if (tribes >= 4) return text + " Tribal bands are common, and most good camping places have been used before.";
        if (tribes >= 1) return text + " A few wandering tribes keep to the margins, following older paths of their own.";
        if (cityStates >= 4) return text + " Many independent gathering places mark the easier ground, drawing travelers and stories.";
        if (cityStates >= 1) return text + " A few independent gathering places stand near water and stone.";
        return text;
    }
}
