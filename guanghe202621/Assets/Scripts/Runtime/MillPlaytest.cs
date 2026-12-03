using UnityEngine;
using UnityEngine.InputSystem;

namespace LevelKit
{
    [DisallowMultipleComponent, RequireComponent(typeof(PlayerActionController))]
    public sealed class MillPlaytest : MonoBehaviour
    {
        private PlayerActionController player;

        private void Awake() => player = GetComponent<PlayerActionController>();

        private void Update()
        {
            var keyboard = Keyboard.current;
            if (GameStateManager.Current != GameState.Playing || keyboard == null ||
                !(keyboard.digit9Key.wasPressedThisFrame || keyboard.numpad9Key.wasPressedThisFrame)) return;

            player.UnlockJump();
            player.UnlockBreak();
            ItemUnlockManager.Unlock(GameItemId.JumpKey);
            ItemUnlockManager.Unlock(GameItemId.Rocinante);
            ItemUnlockManager.Unlock(GameItemId.Cardboard);
        }
    }
}
