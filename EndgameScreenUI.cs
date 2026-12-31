using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public sealed class EndgameScreenUI : MonoBehaviour
{
    [SerializeField] private Image illustration;
    [SerializeField] private AspectRatioFitter illustrationCover;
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

    private void Awake()
    {
        AddButton("Load Game", -1, LoadGame);
        AddButton("Exit Game", 1, ExitGame);
    }

    // Two more buttons that look like the Main Menu button, left and right of it.
    private void AddButton(string label, int side, UnityAction action)
    {
        Button button = Instantiate(mainMenuButton, mainMenuButton.transform.parent);
        button.name = label + " Button";
        button.GetComponentInChildren<TMP_Text>(true).text = label;
        button.onClick = new Button.ButtonClickedEvent();
        button.onClick.AddListener(action);
        var rect = (RectTransform)button.transform;
        rect.anchoredPosition += new Vector2(side * (rect.rect.width + 24f), 0f);
    }

    public void Present(VictoryResult result, CivData player, string leaderName)
    {
        Sprite art = player == null ? null : result.PlayerWon ? player.victoryIllustration : player.defeatIllustration;
        illustration.sprite = art;
        illustration.enabled = art != null;
        illustrationCover.enabled = art != null;
        if (art != null)
            illustrationCover.aspectRatio = art.rect.width / art.rect.height;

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
        playerCivilization.text = player != null ? player.civName : string.Empty;
        playerLeader.text = leaderName ?? string.Empty;
        if (EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject(mainMenuButton.gameObject);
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
