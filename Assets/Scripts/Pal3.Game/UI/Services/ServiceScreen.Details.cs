// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Services
{
    using System;
    using Party;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed partial class ServiceScreen
    {
        private void DrawHotel()
        {
            float u = _u;
            float w = _rightWidth;
            _scene = Add(_sheet, new Image { image = _menu.Backdrop, scaleMode = ScaleMode.ScaleAndCrop },
                new Rect(9 * u, 9 * u, w - 18 * u, 253 * u));
            var shadow = Box(_sheet, new Rect(9 * u, 110 * u, w - 18 * u, 152 * u));
            shadow.generateVisualContent += c => MenuArt.Gradient(c, c.visualElement.contentRect, Color.clear, new Color(0, 0, 0, .84f), true);
            Text(_sheet, "旅途小憩", new Rect(34 * u, 177 * u, w - 68 * u, 78 * u), 1.75f, "gold");
            Paragraph(_sheet, string.IsNullOrWhiteSpace(_data.Message) ? T("客官，歇歇脚吧。", "客官，歇歇腳吧。") : _data.Message,
                new Rect(34 * u, 270 * u, w - 68 * u, 92 * u), 1.18f, TextAnchor.MiddleCenter);
            Box(_sheet, new Rect(24 * u, 372 * u, w - 48 * u, 1), "line");
            var members = _data.Members;
            float stride = (w - 44 * u) / Mathf.Max(1, members.Length);
            for (int i = 0; i < members.Length; i++)
            {
                var member = members[i];
                float x = 22 * u + i * stride;
                float face = Mathf.Min(68 * u, stride * .41f);
                Face(_sheet, member, new Rect(x, 397 * u, face, 95 * u), cropTop: false);
                x += face + 6 * u;
                float space = stride - face - 17 * u;
                Text(_sheet, member.Name, new Rect(x, 382 * u, space, 45 * u), Mathf.Min(1.06f, space / (member.Name.Length * _unit)));
                for (int j = 0; j < 3; j += 2)
                {
                    float y = (439 + j * 17) * u;
                    Text(_sheet, VitalNames[j].ToString(), new Rect(x, y - 16 * u, 24 * u, 32 * u), .86f).style.color = Vitals[j];
                    Track(_sheet, new Rect(x + 23 * u, y, space - 23 * u, 5 * u), Vitals[j], member.Current[j] / (float)Math.Max(1, member.Maximum[j]));
                }
            }
            Box(_sheet, new Rect(24 * u, 509 * u, w - 48 * u, 1), "line");
            Text(_sheet, T("恢复全队的精与神", "恢復全隊的精與神"), new Rect(30 * u, 522 * u, w - 60 * u, 45 * u), 1.02f, "muted");
            Text(_sheet, Balance, new Rect(30 * u, 565 * u, w - 60 * u, 57 * u), 1.23f, "gold", TextAnchor.MiddleRight)
                .style.color = _menu.Money < _data.Price ? Vitals[0] : Gold;
        }

        private void Ring(float y, float diameter)
        {
            float x = _rightWidth / 2;
            StageArt(_sheet, "Glow", x, y, diameter * 1.47f, Accent).style.opacity = .52f;
            _halo = StageArt(_sheet, "Halo", x, y, diameter, Gold);
            _halo.style.opacity = .65f;
        }

        private void DrawProduct()
        {
            float u = _u;
            float w = _rightWidth;
            var entry = Recipe;
            int item = entry?.ProductId ?? (_data.Product > 0 ? _data.Product : Choice.Item);
            string name = entry?.ProductName ?? _data.ProductName ?? Choice.Label;
            float y = (entry == null ? 186 : 135) * u;
            float diameter = (entry == null ? 330 : 241) * u;
            Ring(y, diameter);
            var inspect = HitBox(_sheet, new Rect((w - diameter) / 2, y - diameter / 2, diameter, diameter), Act.Inspect);
            var thumbnail = ItemIcon(inspect, item, new Rect(0, 0, diameter, diameter));
            thumbnail.style.visibility = Visibility.Hidden;
#if PAL3
            if (entry?.IsMedicine == true)
                _rear = LightLayer(inspect, diameter);
#endif
            float size = diameter * .76f;
            ShowItem(inspect, new Rect((diameter - size) / 2, (diameter - size) / 2, size, size), item, name, thumbnail, true, entry != null ? _data.Summary : null);
#if PAL3
            if (entry?.IsMedicine == true)
                _front = LightLayer(inspect, diameter);
#endif
            Icon(_sheet, "Inspect", w - 70 * u, 53 * u, 34 * u, Accent);
            HitBox(_sheet, new Rect(w - 85 * u, 22 * u, 65 * u, 64 * u), Act.Inspect);
            float top = y + diameter / 2;
            Text(_sheet, name, new Rect(17 * u, top, w - 34 * u, 62 * u), 1.59f, "gold", TextAnchor.MiddleCenter);
            if (entry == null)
            {
                Paragraph(_sheet, _data.Product > 0 ? _data.Message : Choice.Detail, new Rect(39 * u, top + 65 * u, w - 78 * u, 192 * u), 1.12f, TextAnchor.MiddleCenter);
                return;
            }

            string verb;
#if PAL3
            verb = entry.IsMedicine ? "合成" : T("冶炼", "冶煉");
            string line = entry.IsMedicine ? $"{entry.ActorName}　·　成功率 {entry.SuccessChance}%" : T("冶炼所需材料", "冶煉所需材料");
            if (entry.ProductFull)
                line += T("　持有已满", "　持有已滿");
            Text(_sheet, line, new Rect(16 * u, 319 * u, w - 32 * u, 46 * u), 1.16f, "muted", TextAnchor.MiddleCenter);
#elif PAL3A
            verb = entry.MissingBlueprint ? "未收集" : entry.NeedsLearning ? T("赠送", "贈送") :
                entry.AlreadyCrafted ? T("已制作", "已製作") : T("制作", "製作");
            string line = entry.ActorName + "　·　" + entry.BlueprintName;
            if (entry.RequiredFavor > 0)
                line += $"　好感 {entry.CurrentFavor}/{entry.RequiredFavor}";
            Text(_sheet, line, new Rect(20 * u, 314 * u, w - 40 * u, 44 * u), 1.07f, "gold", TextAnchor.MiddleCenter);
#endif
            int count = entry.Materials.Count;
            float stride = Mathf.Min(261 * u, (w - 44 * u) / Math.Max(1, count));
            for (int i = 0; i < count; i++)
            {
                var material = entry.Materials[i];
                float x = (w - stride * count) / 2 + i * stride;
                var cell = Box(_sheet, new Rect(x, 373 * u, stride - 5 * u, 85 * u), "stats");
                float side = Mathf.Min(68 * u, .29f * stride);
                ItemIcon(cell, material.ItemId, new Rect(9 * u, (85 * u - side) / 2, side, side), "item-icon");
                float space = stride - side - 34 * u;
                Text(cell, material.Name, new Rect(side + 17 * u, 0, space, 44 * u), Mathf.Min(1.1f, space / ((material.Name.Length + .3f) * _unit)));
                Text(cell, $"{material.Owned} / {material.Required}", new Rect(side + 17 * u, 39 * u, space, 42 * u), 1.02f)
                    .style.color = material.Owned >= material.Required ? Mint : Vitals[0];
            }
#if PAL3A
            float inset = 30 * u;
            if (_data.Portrait != null)
            {
                Add(_sheet, new Image { sprite = _data.Portrait, scaleMode = ScaleMode.ScaleToFit }, new Rect(inset, 451 * u, 76 * u, 76 * u));
                inset += 86 * u;
            }
            Paragraph(_sheet, entry.Speech?.Replace("：\n", "："), new Rect(inset, 463 * u, w - inset - 30 * u, 80 * u), 1.02f,
                _data.Portrait == null ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft);
#elif PAL3
            string condition = entry.CanCraft ? T("材料齐备", "材料齊備") : entry.ProductFull ? T("该物品持有数量已达上限", "該物品持有數量已達上限") :
                entry.MissingMaterials ? "材料不足" : T("暂时无法制作", "暫時無法製作");
            Text(_sheet, condition, new Rect(25 * u, 469 * u, w - 50 * u, 62 * u), 1.08f, "muted", TextAnchor.MiddleCenter);
#endif
            Button(_sheet, new Rect(w / 2 - 154 * u, 551 * u, 308 * u, 65 * u), verb, Act.Use, true, entry.CanLearn || entry.CanCraft);
        }

        protected override void OnFrame()
        {
            base.OnFrame();
            if (!Interactive)
                return;
            if (_halo != null && !BlockTabs)
                _halo.style.rotate = new Rotate(new Angle(Time.unscaledTime * 5f % 360));
#if PAL3
            if (IsPresenting)
                AnimateMedicine();
#endif
        }

#if PAL3
        private VisualElement _front;
        private VisualElement _rear;
        private float _started;
        private Action _finish;

        internal bool IsPresenting => _finish != null;

        private System.Collections.IEnumerator _audio;

        internal void CancelMedicine()
        {
            _finish = null;
            if (_audio == null)
                return;
            StopCoroutine(_audio);
            (_audio as IDisposable)?.Dispose();
            _audio = null;
        }

        protected override void ReleaseResources()
        {
            CancelMedicine();
            base.ReleaseResources();
        }

        internal void PresentMedicine((bool committed, bool succeeded, string feedback) result, Action resume, Action<string> sound, System.Collections.IEnumerator audio)
        {
            if (!result.committed)
            {
                Ask(T("药品合成", "藥品合成"), result.feedback, resume, "知道了", null);
                return;
            }

            _started = Time.unscaledTime;
            _finish = () =>
            {
                sound(result.succeeded ? "wa006" : "wa007");
                Ask(result.succeeded ? "合成成功" : T("合成失败", "合成失敗"), result.feedback, resume, "知道了", null);
            };
            _audio = audio;
            if (_audio != null)
                StartCoroutine(_audio);
            ResetInput();
            Navigation();
        }

        private VisualElement LightLayer(VisualElement parent, float diameter)
        {
            var glow = Load<Texture2D>("UI/Party/CatalogueGlow");
            var layer = Box(parent, new Rect(0, 0, diameter, diameter));
            layer.generateVisualContent += context =>
            {
                if (IsPresenting)
                    ExhibitLight.Orbit(context, diameter, (Time.unscaledTime - _started) * .55f, layer == _front,
                        glow, ExhibitLight.Amber);
            };
            return layer;
        }

        private void AnimateMedicine()
        {
            float t = Mathf.Clamp01((Time.unscaledTime - _started) / 3);
            float pulse = Mathf.Sin(Mathf.PI * t);
            float scale = 1 + pulse * .18f;
            _halo.style.rotate = new Rotate(new Angle(_started * 5 + t * t * 720));
            _halo.style.scale = new Scale(Vector3.one * scale);
            _halo.style.opacity = .65f + .35f * pulse;
            _rear.MarkDirtyRepaint();
            _front.MarkDirtyRepaint();
            if (t < 1)
                return;
            var complete = _finish;
            CancelMedicine();
            complete();
        }
#endif
    }
}
