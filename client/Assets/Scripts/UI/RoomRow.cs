using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>One row of the room list: room number, players and a Join button</summary>
public class RoomRow : MonoBehaviour {
    [SerializeField] TMP_Text nameText;
    [SerializeField] TMP_Text playersText;
    [SerializeField] Button joinButton;

    public void Set(RoomInfo room, bool canJoin, Action<int> onJoin) {
        nameText.text = "Room " + room.Number;
        if (room.White == null)
            playersText.text = "empty";
        else if (room.Black == null)
            playersText.text = room.White + " is waiting";
        else
            playersText.text = room.White + " vs " + room.Black;

        joinButton.interactable = canJoin && !room.IsFull;
        joinButton.onClick.RemoveAllListeners();
        int number = room.Number;
        joinButton.onClick.AddListener(() => onJoin(number));
    }
}
