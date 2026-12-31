using TMPro;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.UI;

public sealed class EndgameScreenUI : MonoBehaviour
{
    [SerializeField] private Image illustration;
    [SerializeField] private AspectRatioFitter illustrationCover;
    [SerializeField] private Image upperScrim;
    [SerializeField] private Image lowerScrim;
    [SerializeField] private Image conditionIcon;
    [SerializeField] private TMP_Text heading;
    [SerializeField] private TMP_Text subtitle;
    [SerializeField] private TMP_Text playerCivilization;
    [SerializeField] private TMP_Text playerLeader;
    [SerializeField] private Button mainMenuButton;
    [SerializeField] private Sprite dominationIcon;
    [SerializeField] private Sprite scienceIcon;
    [SerializeField] private Sprite cultureIcon;
    [SerializeField] private Color victoryColor = new Color(0.84f, 0.71f, 0.44f);
    [SerializeField] private Color defeatColor = new Color(0.77f, 0.80f, 0.83f);

    private AsyncOperationHandle<Sprite> artwork;
    private Texture2D fromTop, fromBottom;

    private void Awake()
    {
        AddButton("Load Game", -1, LoadGame);
        AddButton("Exit Game", 1, ExitGame);
        upperScrim.sprite = Fade(ref fromTop, false);
        lowerScrim.sprite = Fade(ref fromBottom, true);
    }

    private void OnDestroy()
    {
        if (artwork.IsValid()) Addressables.Release(artwork);
        if (fromTop != null) Destroy(fromTop);
        if (fromBottom != null) Destroy(fromBottom);
    }

    // The dark bands behind the text melt into the picture instead of ending in a hard line.
    private static Sprite Fade(ref Texture2D texture, bool darkBelow)
    {
        const int Rows = 64;
        texture = new Texture2D(1, Rows, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
        for (int y = 0; y < Rows; y++)
        {
            float dark = darkBelow ? 1f - y / (Rows - 1f) : y / (Rows - 1f);
            texture.SetPixel(0, y, new Color(1f, 1f, 1f, Mathf.SmoothStep(0f, 1f, dark)));
        }
        texture.Apply(false, true);
        return Sprite.Create(texture, new Rect(0f, 0f, 1f, Rows), new Vector2(0.5f, 0.5f));
    }

    // Two more buttons that look like the Main Menu button, left and right of it.
    private void AddButton(string label, int side, UnityAction action)
    {
        Button button = Instantiate(mainMenuButton, mainMenuButton.transform.parent);
        button.name = label + " Button";
        button.GetComponentInChildren<TMP_Text>(true).text = label.ToUpperInvariant();
        button.onClick = new Button.ButtonClickedEvent();
        button.onClick.AddListener(action);
        var rect = (RectTransform)button.transform;
        rect.anchoredPosition += new Vector2(side * (rect.sizeDelta.x + 8f), 0f);
    }

    public void Present(VictoryResult result, CivData player, string leaderName)
    {
        illustration.enabled = illustrationCover.enabled = false;
        AssetReferenceSprite art = player == null ? null : result.PlayerWon ? player.victoryIllustration : player.defeatIllustration;
        if (art != null && art.RuntimeKeyIsValid())
        {
            artwork = Addressables.LoadAssetAsync<Sprite>(art.RuntimeKey);
            artwork.Completed += ShowArtwork;
        }

        heading.text = result.PlayerWon ? "VICTORY" : "DEFEAT";
        heading.color = result.PlayerWon ? victoryColor : defeatColor;
        subtitle.text = !result.Type.HasValue
            ? string.IsNullOrWhiteSpace(result.Reason) ? "Match Concluded" : result.Reason
            : !result.PlayerWon && !string.IsNullOrWhiteSpace(result.WinnerCivName)
                ? $"{result.TypeDisplayName} — {result.WinnerCivName}"
                : result.TypeDisplayName;
        conditionIcon.sprite = result.Type switch
        {
            VictoryType.Domination => dominationIcon,
            VictoryType.Science => scienceIcon,
            VictoryType.Culture => cultureIcon,
            _ => null
        };
        conditionIcon.enabled = conditionIcon.sprite != null;
        if (!conditionIcon.enabled) subtitle.rectTransform.anchoredPosition += new Vector2(0f, 36f); // closes the gap of the missing icon
        playerCivilization.text = player != null ? player.civName : string.Empty;
        playerLeader.text = leaderName ?? string.Empty;
        if (EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject(mainMenuButton.gameObject);
    }

    private void ShowArtwork(AsyncOperationHandle<Sprite> loaded)
    {
        if (this == null || loaded.Status != AsyncOperationStatus.Succeeded || loaded.Result == null) return;
        Sprite art = loaded.Result;
        illustration.sprite = art;
        illustrationCover.aspectRatio = art.rect.width / art.rect.height;
        illustration.enabled = illustrationCover.enabled = true;
        illustration.canvasRenderer.SetAlpha(0f);
        illustration.CrossFadeAlpha(1f, 0.8f, true);
    }

    public void ReturnToMainMenu()
    {
        if (GameManager.Instance != null)
            GameManager.Instance.EndGame();
    }

    private void LoadGame()
    {
        if (PauseMenuManager.Instance == null) return;
        // This screen lies above everything else, so it has to step behind the list of saves while that is open.
        var canvas = GetComponent<Canvas>();
        int order = canvas.sortingOrder;
        canvas.sortingOrder = 990;
        PauseMenuManager.Instance.ShowLoadMenuAfterMatch(() => { if (canvas != null) canvas.sortingOrder = order; });
    }

    private void ExitGame()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
}
