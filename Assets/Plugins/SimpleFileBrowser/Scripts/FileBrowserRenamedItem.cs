using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
using UnityEngine.InputSystem;
#endif

namespace SimpleFileBrowser
{
	public class FileBrowserRenamedItem : MonoBehaviour
	{
		public delegate void OnRenameCompleted( string filename );

#pragma warning disable 0649
		[SerializeField]
		private Image background;

		[SerializeField]
		private Image icon;

		[SerializeField]
		private InputField nameInputField;
		public InputField InputField { get { return nameInputField; } }
#pragma warning restore 0649

		private OnRenameCompleted onRenameCompleted;

		private void Awake()
		{
			nameInputField.onEndEdit.AddListener( CancelOnEndEdit );
		}

		private void OnDestroy()
		{
			nameInputField.onEndEdit.RemoveListener( CancelOnEndEdit );
		}

		// InputField raises onSubmit before onEndEdit. A plain focus loss cancels the edit.
		private void CancelOnEndEdit( string _ )
		{
			OnInputFieldEndEdit( string.Empty );
		}

		private RectTransform m_transform;
		public RectTransform TransformComponent
		{
			get
			{
				if( m_transform == null )
					m_transform = (RectTransform) transform;

				return m_transform;
			}
		}

		public void Show( string initialFilename, Color backgroundColor, Sprite icon, OnRenameCompleted onRenameCompleted )
		{
			background.color = backgroundColor;
			this.icon.sprite = icon;
			this.onRenameCompleted = onRenameCompleted;

			transform.SetAsLastSibling();
			gameObject.SetActive( true );

			nameInputField.text = initialFilename;
			nameInputField.ActivateInputField();
		}

#if UNITY_EDITOR || UNITY_STANDALONE || UNITY_WSA || UNITY_WSA_10_0
		private void LateUpdate()
		{
			// Don't allow scrolling with mouse wheel while renaming a file or creating a folder
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
			if( Mouse.current != null && Mouse.current.scroll.ReadValue().y != 0f )
#else
			if( Input.mouseScrollDelta.y != 0f )
#endif
				nameInputField.DeactivateInputField();
		}
#endif

		public void OnInputFieldEndEdit( string filename )
		{
			OnRenameCompleted completed = onRenameCompleted;
			if( completed == null )
				return;

			EventSystem events = EventSystem.current;
			bool ownedFocus = events && !events.alreadySelecting && events.currentSelectedGameObject == nameInputField.gameObject;
			onRenameCompleted = null;
			gameObject.SetActive( false );

			if( ownedFocus && events.currentSelectedGameObject == nameInputField.gameObject )
				events.SetSelectedGameObject( null );

			completed( filename );

			// A submitted edit owned the selection. A pointer click that ended editing will select its own target.
			if( ownedFocus && events && !events.currentSelectedGameObject )
				FileBrowser.RestoreFileListFocus( keepTextFocus: false );
		}
	}
}
