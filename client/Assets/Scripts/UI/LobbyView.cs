using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Lobby panel: the room list with a Join button per room, and Logout.
/// Raises JoinRequested and LogoutRequested; Session sets what it shows.
/// </summary>
public class LobbyView : MonoBehaviour {
    [SerializeField] TMP_Text nickText;
    [SerializeField] Transform roomList;
    [SerializeField] RoomRow roomRowPrefab;
    [SerializeField] Button logoutButton;
    [SerializeField] TMP_Text statusText;

    [SerializeField] Color infoColor = new Color32(0xAE, 0xB4, 0xBE, 0xFF);
    [SerializeField] Color errorColor = new Color32(0xF2, 0x77, 0x7A, 0xFF);

    public event Action<int> JoinRequested;
    public event Action LogoutRequested;

    readonly List<RoomRow> rows = new List<RoomRow>();
    RoomInfo[] rooms = new RoomInfo[0];
    bool interactable = true;

    void Awake() {
        logoutButton.onClick.AddListener(() => LogoutRequested?.Invoke());
    }

    public void SetNick(string nick) {
        nickText.text = "Logged in as " + nick;
    }

    public void ShowRooms(RoomInfo[] newRooms) {
        rooms = newRooms;
        UpdateRows();
    }

    // false while waiting for a reply
    public void SetInteractable(bool value) {
        interactable = value;
        logoutButton.interactable = value;
        UpdateRows();
    }

    public void ShowStatus(string text) {
        statusText.color = infoColor;
        statusText.text = text;
    }

    public void ShowError(string text) {
        statusText.color = errorColor;
        statusText.text = text;
    }

    // the room count of a server never changes, so the rows are reused instead of rebuilt
    void UpdateRows() {
        while (rows.Count < rooms.Length)
            rows.Add(Instantiate(roomRowPrefab, roomList));
        while (rows.Count > rooms.Length) {
            Destroy(rows[rows.Count - 1].gameObject);
            rows.RemoveAt(rows.Count - 1);
        }
        for (int i = 0; i < rooms.Length; i++)
            rows[i].Set(rooms[i], interactable, room => JoinRequested?.Invoke(room));
    }
}
