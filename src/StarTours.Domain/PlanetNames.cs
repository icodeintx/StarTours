namespace StarTours.Domain;

/// <summary>Readable world names, independent of sector labels, products, and graph generation.</summary>
public static class PlanetNames
{
    private static readonly string[] Primary = Words("""
        Aderyn Aetheria Akari Alcyon Bastion Althea Amaranth Redoubt Solace Anthea
        Aramoor Arcadia Arctura Arden Aridia Arken Asterion Astraea Ataraxia Aurelia
        Nacre Avira Azura Fathom Harrier Bellatrix Borealis Brannoc Brekka Brigid
        Caelum Caldera Calista Moraine Calypso Caradoc Saltmarsh Celadon Celestria Cerelia
        Lantern Firefly Cobalt Coralia Corvanna Cyrene Daedala Dalrion Wayfarer Danica
        Voyager Demeria Destria Dione Dorado Dravenn Dulcinea Crescent Eirene Halite
        Eldoria Elestra Elowen Elyria Emberlyn Sundial Compass Eos Eridane Esmera
        Nautilus Etherea Dolomite Evadne Evera Fadira Faelan Farallon Almandine Aventurine
        Tessera Firenza Florana Freyra Galatea Galendra Galdor Vermilion Ghalia Girelle
        Glaciera Malachora Halcyon Talisker Harana Hespera Hibernia Avalon Hydrala Ianthe
        Bramble Illyra Fablehaven Incarnadine Iolana Irielle Sirocco Valerian Ivorya Hyacinth
        Kismet Reverie Jorunn Nebula Kaelith Kaimana Stratos Meridianus Karensa Sanctuary
        Kerith Kestra Tapestry Kirana Koralia Korrin Kythera Laelia Paragon Boreal
        Lavinia Leandra Astrid Sedona Lorien Lucerna Adagio Carillon Maelis Magnolia
        Tern Maravia Marisol Osprey Meridia Mirabel Mirelle Linnet Moira Myrrha
        Naelia Swallow Narissa Trident Nereia Nerissa Resolute Intrepid Mariner Endeavour
        Faraday Odelia Olyra Hawthorn Onyxia Ophira Orabela Orinthia Orlanna Hawking
        Mendel Palladia Paravel Pelagia Perennia Phaedra Phoena Octavia Pirelle Pyrrha
        Coronet Capstone Quintera Raelia Saffron Cinnamon Rhenna Tamarind Rhyssa Acacia
        Baobab Sequoia Rowenna Ruelle Mangrove Banyan Acorn Saphira Sariel Foxglove
        Selene Heliotrope Dahlia Serenna Iris Amaryllis Verbena Solenne Vervain Sorelle
        Azalea Poppy Talisra Camellia Acadia Tariel Tavera Tycho Lovelace Thalassa
        Keel Thessa Thyria Tirana Meridianne Torenna Trillia Halden Talon Umbriel
        Obelisk Urden Uthera Citadel Basilica Valenne Rampart Varuna Fossil Truffle
        Veridia Vespera Virelle Viridia Quiver Driftwood Waverra Keepsake Promise Epitaph
        Wisteria Wrenna Ballad Cadence Xanthe Anthem Xenia Xyrella Overture Yavanna
        Lullaby Ysolde Nocturne Sonata Zarelle Minuet Staccato Zephyria Fresco Zoraya
        Acantha Adrastea Ailsa Alabaster Altamira Amethyst Anemone Anvil Aphelia Aravelle
        Ardent Asterfall Aubade Auriga Avocet Basalt Bellwether Beryl Bracken Bravura
        Briar Caledon Cambria Mosaic Caravel Cascadia Celandine Cerulea Chalcedon Chrysola
        Citrine Clarity Concordia Copal Cordelia Aquarelle Daylily Patina Diadem Vellum
        Elaris Elloria Empyrea Equinox Evania Fable Faloria Fallow Fennel Feronia
        Flare Galene Gannet Geode Glarona Harmonia Helia Heliodor Hiraeth Horizon
        Iridion Isolde Iverna Jasper Jovina Kestrel Kyanite Lacuna Lapis Laverna
        Lazuli Lodestar Madrigal Malachite Marigold Meridian Mistral Inkstone Papyrus Morwen
        Mycelia Niraya Norell Obsidian Chanterelle Opaline Orielle Palisade Penumbra Peregrine
        Peridot Petalia Petrichor Plumeria Polaris Juncture Palindrome Radiance Ravel Rhapsody
        Rivenna Sable Selenite Seraphine Sidereal Labyrinth Solstice Soraya Oculus Monolith
        Tansy Tempest Threnody Topaz Tranquil Brimstone Umber Hearthstone Valea Meteorite
        Verity Virelia Vitoria Vulpina Wildera Telluric Xylaria Yonder Zephyr Zircon
        """).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    private static readonly string[] Roots = Words("""
        Amber Ash Aspen Autumn Azure Birch Black Blue Brass Bright Bronze Cedar
        Cinder Cloud Cobalt Copper Coral Crimson Crystal Dawn Deep Dusk Eagle East
        Elder Ember Emerald Falcon Far Fern Fire Flint Frost Garnet Ghost Glass
        Gold Granite Green Grey Hazel Heather High Hollow Honey Ice Indigo Iron
        Ivory Jade Juniper Lapis Lark Laurel Lavender Lilac Lily Lion Lunar Maple
        Marble Meadow Mist Moon Moss Night North Oak Ocean Onyx Opal Orchid
        Pearl Pine Plum Polar Quartz Rain Raven Red Reed Rime River Rose
        Ruby Russet Rust Sable Sage Sand Scarlet Sea Shadow Shale Shell Silver
        Sky Snow Solar South Sparrow Spring Star Steel Stone Storm Summer Sun
        Swan Swift Tawny Teal Thorn Thunder Tiger Twilight Umber Verdant Violet West
        White Wild Willow Wind Winter Wolf Wren Yellow Yew Zephyr Golden Silent
        """);
    private static readonly string[] Endings = Words("""
        anchor arch ascent bank barrow basin beacon bend bloom bough bourne breeze
        brook cairn canopy cascade chasm cove crag crest crown dale dawn dell
        depth down dream drift dune echo edge ember fall far field finch
        fire flame flare flight flow ford forge frost gale garden gate glade
        glass gleam glen glow grove harbor haven hearth heath hedge hollow horizon
        isle keep lake landing lantern leaf light lily loom march marsh meadow
        mere mist moor nest oasis orchard passage peak pine plain plume point
        prism quest rain reach reef rest ridge rise rock root rose rune
        sail scar shade shore song spire spring star stead stone strand stream
        summit tide trail vale veil venture verge view watch water way well
        whisper wild willow wind wing wish wood wren yard zenith zephyr zone
        """);

    public static IReadOnlyList<string> Catalog { get; } = Array.AsReadOnly(Primary
        .Concat(Roots.SelectMany(root => Endings.Where(ending => !root.Equals(ending, StringComparison.OrdinalIgnoreCase))
            .Select(ending => root + ending)))
        .Where(name => !name.Equals("Terra", StringComparison.OrdinalIgnoreCase))
        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray());

    internal static string[] Sequence(Func<int, int> next)
    {
        var names = Catalog.ToArray();
        // Smaller universes draw from the hand-authored names first. Larger worlds then
        // use word combinations, without numeric suffixes or duplicate planet names.
        Shuffle(0, Primary.Length);
        Shuffle(Primary.Length, names.Length);
        return names;

        void Shuffle(int start, int end)
        {
            for (var i = end - 1; i > start; i--)
            {
                var target = start + next(i - start + 1);
                (names[i], names[target]) = (names[target], names[i]);
            }
        }
    }

    private static string[] Words(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
}
