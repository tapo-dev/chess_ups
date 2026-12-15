using System;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Login panel: checks the address, port and nick and raises ConnectRequested.
/// Connecting is the Session's job, which also sets what the panel shows.
/// </summary>
public class LoginView : MonoBehaviour {
    [SerializeField] TMP_InputField addressField;
    [SerializeField] TMP_InputField portField;
    [SerializeField] TMP_InputField nickField;
    [SerializeField] Button connectButton;
    [SerializeField] TMP_Text statusText;

    [SerializeField] Color infoColor = new Color32(0xAE, 0xB4, 0xBE, 0xFF);
    [SerializeField] Color errorColor = new Color32(0xF2, 0x77, 0x7A, 0xFF);

    // raised with checked values when the player clicks Connect
    public event Action<string, int, string> ConnectRequested;

    void Awake() {
        connectButton.onClick.AddListener(Submit);
        // Enter in any field works like the button
        addressField.onSubmit.AddListener(_ => Submit());
        portField.onSubmit.AddListener(_ => Submit());
        nickField.onSubmit.AddListener(_ => Submit());
        ShowStatus("");
    }

    void Submit() {
        if (!connectButton.interactable)
            return; // locked while connecting

        string address = addressField.text.Trim();
        if (!IsValidAddress(address)) {
            ShowError("Enter a valid server address (IP or hostname).");
            return;
        }

        if (!int.TryParse(portField.text.Trim(), out int port) || port < 1 || port > 65535) {
            ShowError("Port must be a number from 1 to 65535.");
            return;
        }

        string nick = nickField.text.Trim();
        if (!Message.IsValidNick(nick)) {
            ShowError("Nickname must be 3-16 letters, digits or _.");
            return;
        }

        ConnectRequested?.Invoke(address, port, nick);
    }
    
    // IPv4 a.b.c.d or a hostname
    static bool IsValidAddress(string address) {
        // digits and dots only: has to be a full IPv4 address
        if (Regex.IsMatch(address, @"^[0-9.]+\z")) {
            string[] parts = address.Split('.');
            if (parts.Length != 4)
                return false;
            foreach (string part in parts) {
                if (!byte.TryParse(part, out _))
                    return false; // empty or over 255
                if (part.Length > 1 && part[0] == '0')
                    return false; // .NET reads "010" as octal (8)
            }
            return true;
        }
        // otherwise a hostname (or IPv6)
        return Uri.CheckHostName(address) != UriHostNameType.Unknown;
    }

    public void ShowStatus(string text) {
        statusText.color = infoColor;
        statusText.text = text;
    }

    public void ShowError(string text) {
        statusText.color = errorColor;
        statusText.text = text;
    }

    // false while connecting and waiting for the LOGIN reply
    public void SetInteractable(bool interactable) {
        addressField.interactable = interactable;
        portField.interactable = interactable;
        nickField.interactable = interactable;
        connectButton.interactable = interactable;
    }
}