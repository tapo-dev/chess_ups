using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Panel shown while alone in a room, waiting for an opponent; raises LeaveRequested</summary>
public class WaitingView : MonoBehaviour {
    [SerializeField] TMP_Text titleText;
    [SerializeField] TMP_Text messageText;
    [SerializeField] Button leaveButton;

    public event Action LeaveRequested;

    void Awake() {
        leaveButton.onClick.AddListener(() => LeaveRequested?.Invoke());
    }

    public void ShowWaiting(int room) {
        titleText.text = "Room " + room;
        messageText.text = "Waiting for an opponent...";
    }

    // false while waiting for a reply
    public void SetInteractable(bool value) {
        leaveButton.interactable = value;
    }
}
