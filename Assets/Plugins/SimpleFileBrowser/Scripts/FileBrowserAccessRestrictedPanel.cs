using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
using UnityEngine.InputSystem;
#endif

namespace SimpleFileBrowser
{
	public class FileBrowserAccessRestrictedPanel : MonoBehaviour
	{
#pragma warning disable 0649
		[SerializeField]
		private Text messageLabel;

		[SerializeField]
		private Button okButton;
#pragma warning restore 0649

		private string defaultMessage;
		private int openedFrame;

		internal void Show( string message = null )
		{
			defaultMessage ??= messageLabel.text;
			messageLabel.text = message ?? defaultMessage;
			openedFrame = Time.frameCount;
			gameObject.SetActive( true );
		}

		internal void RestoreFocus( EventSystem events )
		{
			okButton.navigation = new Navigation { mode = Navigation.Mode.Explicit };
			if( events.currentSelectedGameObject != okButton.gameObject )
				okButton.Select();
		}

#if UNITY_EDITOR || UNITY_STANDALONE || UNITY_WSA || UNITY_WSA_10_0
		private void LateUpdate()
		{
			if( openedFrame == Time.frameCount )
				return;
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
			if( Keyboard.current != null )
#endif
			{
				// Handle keyboard shortcuts
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
				if( Keyboard.current[Key.Enter].wasPressedThisFrame || Keyboard.current[Key.NumpadEnter].wasPressedThisFrame || Keyboard.current[Key.Escape].wasPressedThisFrame )
#else
				if( Input.GetKeyDown( KeyCode.Return ) || Input.GetKeyDown( KeyCode.KeypadEnter ) || Input.GetKeyDown( KeyCode.Escape ) )
#endif
					OKButtonClicked();
			}
		}
#endif

		internal void RefreshSkin( UISkin skin )
		{
			Image background = GetComponentInChildren<Image>();
			background.color = skin.PopupPanelsBackgroundColor;
			background.sprite = skin.PopupPanelsBackground;

			skin.ApplyTo( okButton );
			skin.ApplyTo( messageLabel, skin.PopupPanelsTextColor );
		}

		public void OKButtonClicked()
		{
			gameObject.SetActive( false );
			FileBrowser.RestoreFileListFocus( keepTextFocus: false );
		}
	}
}
