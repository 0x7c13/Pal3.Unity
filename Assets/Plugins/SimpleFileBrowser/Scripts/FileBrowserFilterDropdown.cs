// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SimpleFileBrowser
{
	public sealed class FileBrowserFilterDropdown : Dropdown
	{
		private GameObject optionList;

		internal bool IsExpanded { get; private set; }

		protected override GameObject CreateDropdownList( GameObject template )
		{
			optionList = base.CreateDropdownList( template );
			return optionList;
		}

		protected override GameObject CreateBlocker( Canvas rootCanvas )
		{
			GameObject blocker = base.CreateBlocker( rootCanvas );
			IsExpanded = true;
			return blocker;
		}

		protected override void DestroyBlocker( GameObject blocker )
		{
			IsExpanded = false;
			base.DestroyBlocker( blocker );
		}

		internal void FocusCurrentOption( EventSystem events )
		{
			GameObject selected = events.currentSelectedGameObject;
			if( !optionList || ( selected && selected.transform.IsChildOf( optionList.transform ) && selected.TryGetComponent<Toggle>( out _ ) ) )
				return;

			foreach( Toggle option in optionList.GetComponentsInChildren<Toggle>() )
			{
				if( option.isOn )
				{
					option.Select();
					return;
				}
			}
		}
	}
}
