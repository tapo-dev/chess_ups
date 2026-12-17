using TMPro;
using UnityEngine;

/// <summary>Bar over all panels, shown while the server is unreachable</summary>
public class ConnectionBanner : MonoBehaviour {
    [SerializeField] TMP_Text messageText;

    public void Show(string text) {
        messageText.text = text;
        gameObject.SetActive(true);
    }

    public void Hide() {
        gameObject.SetActive(false);
    }
}
