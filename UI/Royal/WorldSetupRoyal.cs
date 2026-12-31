using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// The screen where a new world is set up, in navy and gold. It turns the authored dropdowns, switches and number fields, which
/// stay hidden behind it, so everything they do keeps working.
/// </summary>
public partial class MainMenuManager
{
    [Header("World Setup Style")]
    [Tooltip("Navy and gold setup screen. Off: the authored one.")]
    [SerializeField] private bool royalSetup = true;

    private RoyalScreen royalWorld;
    private RawImage royalPlanet;
    private bool royalWorldDirty;

    /// <summary>Draws the setup screen again with the next frame.</summary>
    private void RedrawWorldSetup() => royalWorldDirty = royalSetup;

    private void LateUpdate()
    {
        if (!royalWorldDirty || gameSetupPanel == null || !gameSetupPanel.activeInHierarchy) return;
        royalWorldDirty = false;
        DrawWorldSetup();
    }

    private void DrawWorldSetup()
    {
        if (royalWorld == null)
        {
            royalPlanet = gameSetupPanel.GetComponentInChildren<RawImage>(true);
            FindAnyObjectByType<MenuPlanetPreviewRenderTexture>(FindObjectsInactive.Include)?.ShowMiddle(0.46f, 1400);
            // The authored controls keep working out of sight, so they stay switched on but are neither drawn nor clicked.
            foreach (Transform child in gameSetupPanel.transform)
            {
                var group = child.GetComponent<CanvasGroup>();
                if (group == null) group = child.gameObject.AddComponent<CanvasGroup>();
                group.alpha = 0f; group.interactable = false; group.blocksRaycasts = false;
            }
            royalWorld = new RoyalScreen("Royal World Setup", gameSetupPanel.transform, RoyalWorldPage.Width, RoyalWorldPage.Height, 1f);
        }
        // The planet moves from one drawing of the screen to the next
        if (royalPlanet != null) royalPlanet.transform.SetParent(royalWorld.Host, false);
        RoyalArea sky = RoyalWorldPage.Draw(royalWorld, WorldModel());
        if (royalPlanet != null)
        {
            royalPlanet.transform.SetParent(sky.Rect, false);
            RoyalArea.Place(royalPlanet.rectTransform, 0f, 0f, sky.W, sky.H);
            royalPlanet.rectTransform.localScale = Vector3.one;
            royalPlanet.raycastTarget = false;
            float shape = royalPlanet.texture != null ? royalPlanet.texture.width / Mathf.Max(1f, royalPlanet.texture.height) : 1f;
            royalPlanet.uvRect = shape >= 1f ? new Rect((1f - 1f / shape) * 0.5f, 0f, 1f / shape, 1f) : new Rect(0f, (1f - shape) * 0.5f, 1f, shape);
        }
        RoyalWorldPage.Frame(sky);
    }

    private RoyalSetting Choice(string label, TMP_Dropdown dropdown, string tip)
    {
        int count = dropdown != null ? dropdown.options.Count : 0, index = dropdown != null ? dropdown.value : 0;
        return new RoyalSetting { label = label, index = index, count = count, value = index < count ? dropdown.options[index].text : string.Empty, tip = tip, choose = i => { dropdown.value = i; RedrawWorldSetup(); } };
    }

    private RoyalSetting Switch(string label, Toggle toggle, string tip) =>
        new RoyalSetting { kind = RoyalSetting.Kind.Switch, label = label, on = toggle != null && toggle.isOn, tip = tip, turn = on => { if (toggle != null) toggle.isOn = on; RedrawWorldSetup(); } };

    private RoyalSetting Number(string label, TMP_InputField input, bool enabled) => new RoyalSetting
    {
        kind = RoyalSetting.Kind.Number, label = label, value = input != null ? input.text : string.Empty, enabled = enabled,
        type = words => { if (input == null || input.text == words) return; input.text = words; input.onEndEdit.Invoke(words); if (input.text != words) RedrawWorldSetup(); }
    };

    private static void Add(List<RoyalSetting> settings, RoyalSetting setting, UnityEngine.Object control) { if (control != null) settings.Add(setting); }

    private RoyalWorldModel WorldModel()
    {
        var model = new RoyalWorldModel
        {
            name = mapTypeName != null ? mapTypeName.text.Replace("Map Type: ", string.Empty).Trim() : string.Empty, description = mapTypeDescription != null ? mapTypeDescription.text : string.Empty,
            back = OnBackToMenuClicked, begin = OnStartGameClicked
        };
        Add(model.peoples, Choice("Rival factions", aiCountDropdown, "Civilizations led by the computer."), aiCountDropdown);
        Add(model.peoples, Choice("City states", cityStateCountDropdown, "Single cities that go their own way."), cityStateCountDropdown);
        Add(model.peoples, Choice("Tribes", tribeCountDropdown, "Peoples who wander and raid."), tribeCountDropdown);
        Add(model.peoples, Choice("Distance between factions", startingSpreadDropdown, "How far apart everyone starts."), startingSpreadDropdown);

        Add(model.land, Choice("Land", landPresetDropdown, "The shape of the land and how much of it there is."), landPresetDropdown);
        Add(model.land, Choice("Map size", mapSizeDropdown, "A larger world takes longer to build and to play."), mapSizeDropdown);
        Add(model.land, Choice("Climate", climatePresetDropdown, "From frozen to scorching."), climatePresetDropdown);
        Add(model.land, Choice("Moisture", moisturePresetDropdown, "How much rain falls, and so where forests and deserts lie."), moisturePresetDropdown);
        Add(model.land, Choice("Terrain", terrainRoughnessDropdown, "How many hills and mountains there are."), terrainRoughnessDropdown);
        Add(model.land, Choice("Waterways", waterwaysDropdown, "How many rivers and lakes there are."), waterwaysDropdown);
        Add(model.land, Choice("Resources", resourcesDropdown, "How much there is to gather and mine."), resourcesDropdown);
        Add(model.land, Choice("Wildlife", animalPrevalenceDropdown, "How many animals roam at the start."), animalPrevalenceDropdown);

        bool random = randomWorldSeedToggle != null && randomWorldSeedToggle.isOn;
        Add(model.seed, Switch("Random seed", randomWorldSeedToggle, "Off: the number beside it always gives the same world."), randomWorldSeedToggle);
        Add(model.seed, Number("Seed", worldSeedInput, !random), worldSeedInput);

        bool beyond = enableNewWorldToggle != null && enableNewWorldToggle.isOn, second = enableSecondNewWorldToggle != null && enableSecondNewWorldToggle.isOn;
        Add(model.beyond, Switch("New world", enableNewWorldToggle, "Continents across the ocean where nobody starts."), enableNewWorldToggle);
        Add(model.beyond, Number("Continents there", newWorldContinentCountInput, beyond), newWorldContinentCountInput);
        Add(model.beyond, Number("Ocean between, in tiles", newWorldBufferInput, beyond), newWorldBufferInput);
        Add(model.beyond, Switch("Second new world", enableSecondNewWorldToggle, "One more, even farther away."), enableSecondNewWorldToggle);
        Add(model.beyond, Number("Ocean between, in tiles", secondNewWorldBufferInput, beyond && second), secondNewWorldBufferInput);
        Add(model.beyond, Switch("Even without oceans", carveNewWorldOnTerrestrialToggle, "Cuts a new world out of the land when there is hardly any sea."), carveNewWorldOnTerrestrialToggle);
        return model;
    }
}
