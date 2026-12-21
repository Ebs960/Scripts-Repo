using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

[DisallowMultipleComponent]
[DefaultExecutionOrder(-100)]
public class MainMenuPresentation : MonoBehaviour
{
    [SerializeField] private MainMenuManager menuManager;
    [SerializeField] private TMP_Text version;

    private Button[] buttons;

    private void Awake()
    {
        if (menuManager == null) menuManager = GetComponentInParent<MainMenuManager>();
        if (menuManager == null)
        {
            Debug.LogError("[Main Menu] No menu manager assigned to the title screen.", this);
            enabled = false;
            return;
        }

        buttons = new[]
        {
            menuManager.newGameButton, menuManager.loadGameButton,
            menuManager.optionsButton, menuManager.quitGameButton
        };
        if (version != null) version.text = "v" + Application.version;
    }

    private void LateUpdate()
    {
        var events = EventSystem.current;
        if (events == null || !events.sendNavigationEvents || events.currentSelectedGameObject != null) return;
        if (events.currentInputModule is not InputSystemUIInputModule input ||
            input.move?.action?.WasPressedThisFrame() != true) return;

        foreach (var button in buttons)
        {
            if (button == null || !button.IsActive() || !button.IsInteractable()) continue;
            button.Select();
            return;
        }
    }

    private void OnDisable()
    {
        var events = EventSystem.current;
        if (events == null || events.alreadySelecting) return;

        var selected = events.currentSelectedGameObject;
        if (selected != null && selected.transform.IsChildOf(transform))
            events.SetSelectedGameObject(null);
    }
}
