// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Saves
{
    using Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed partial class SaveScreen
    {
        private void LoadingLibrary()
        {
            var (preview, area) = Columns(false);
            float h = Mathf.Min(preview.height, preview.width * .61f);
            Box(_page, new Rect(preview.x, preview.center.y - h / 2, preview.width, h), "skeleton");
            float step = area.height / 5;
            for (int i = 0; i < 5; i++)
            {
                float y = area.y + step * i;
                Box(_page, new Rect(area.x, y + step * .16f, area.width * .26f, step * .68f), "skeleton");
                float x = area.x + area.width * .32f;
                Box(_page, new Rect(x, y + step * .24f, area.width * .49f, step * .18f), "skeleton");
                Box(_page, new Rect(x, y + step * .6f, area.width * .33f, step * .14f), "skeleton");
            }
            Text(_page, T("正在查找存档…", "正在查找存檔…"), preview, 1.08f, "muted", TextAnchor.MiddleCenter);
        }

        private void EmptyLibrary()
        {
            float u = _unit;
            var area = _body;
            area.yMax = _footer.yMax;
            string title = T("暂无存档", "暫無存檔");
            string detail = T("在游戏中保存进度后，就能从这里继续。", "在遊戲中保存進度後，就能從這裡繼續。");
            string caption = T("导入存档", "匯入存檔");
            var action = SaveAction.Import;
            if (_model.Failed)
            {
                title = T("无法获取存档列表", "無法取得存檔列表");
                detail = T("请检查存档目录的访问权限后重试。", "請檢查存檔目錄的存取權限後重試。");
                caption = "返回";
                action = SaveAction.Back;
            }
            else if (!_model.HasEntries && _model.ProtectedSlots)
            {
                title = T("暂无可读取的存档", "暫無可讀取的存檔");
                detail = T("部分存档无法读取，已保留原文件。", "部分存檔無法讀取，已保留原檔案。");
            }
            else if (_model.HasEntries)
            {
                var strip = LoadTabs(Columns(false).Options);
                if (_portrait)
                    Landscape(_page, Columns(false).Preview);
                area.yMin = strip.yMax;
                title = _model.Filter == 1 ? T("暂无手动存档", "暫無手動存檔") : T("暂无自动存档", "暫無自動存檔");
                detail = T("切换到「全部」查看其他存档。", "切換到「全部」查看其他存檔。");
                caption = T("查看全部", "查看全部");
                action = SaveAction.ShowAll;
            }

            float width = Mathf.Min(16 * u, area.width);
            float h = _footer.height;
            bool separatePreview = _portrait && _model.HasEntries;
            float art = separatePreview ? 0 : Mathf.Max(0, Mathf.Min(13 * u, area.width / 3, area.height - 9 * u - h));
            float x = area.center.x;
            float y = area.y + (area.height - art - 8 * u - h) * .4f;
            if (art > 0)
                Landscape(_page, new Rect(area.x, y, area.width, art));
            y += art;
            var line = new Rect(area.x, y, area.width, 3 * u);
            Text(_page, title, line, 1.72f, "gold", TextAnchor.MiddleCenter);
            line.y += 2.7f * u;
            Text(_page, detail, line, 1.02f, "muted", TextAnchor.MiddleCenter);
            Button(new Rect(x - width / 2, y + 7.6f * u, width, h), action, caption, "primary");
        }
    }
}
