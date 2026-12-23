using FFXIVClientStructs.FFXIV.Client.Graphics;
using FFXIVClientStructs.FFXIV.Client.System.Memory;
using FFXIVClientStructs.FFXIV.Component.GUI;
using System;
using System.Numerics;

namespace EnmityHp
{
    internal sealed unsafe class HpTextNode : IDisposable
    {
        private readonly AtkComponentButton* row;
        private readonly AtkTextNode* text;
        private readonly AtkResNode*[] castNodes;
        private float castOffset;

        private HpTextNode(AtkComponentButton* row, AtkTextNode* text)
        {
            this.row = row;
            this.text = text;
            // Cast label, background, progress fill, and track.
            castNodes =
            [
                row->UldManager.SearchNodeById(4),
                row->UldManager.SearchNodeById(5),
                row->UldManager.SearchNodeById(7),
                row->UldManager.SearchNodeById(8),
            ];
        }

        public static HpTextNode Create(AtkComponentButton* row, AtkTextNode* name)
        {
            if (row == null || name->ParentNode == null) return null;

            var text = IMemorySpace.GetUISpace()->Create<AtkTextNode>();
            if (text == null) return null;

            text->NodeId = 0x454850;
            text->Type = NodeType.Text;
            text->NodeFlags = NodeFlags.AnchorLeft | NodeFlags.AnchorTop | NodeFlags.Enabled;
            text->DrawFlags = 12;
            text->SetWidth(200);
            text->SetHeight(name->Height);
            text->SetAlignment(AlignmentType.Left);

            // Keep the suffix in the same enemy row so it inherits its HUD transform.
            var node = &text->AtkResNode;
            node->ParentNode = name->ParentNode;
            node->PrevSiblingNode = name->PrevSiblingNode;
            node->NextSiblingNode = &name->AtkResNode;
            if (node->PrevSiblingNode != null)
                node->PrevSiblingNode->NextSiblingNode = node;
            name->PrevSiblingNode = node;
            node->ParentNode->ChildCount++;
            row->UldManager.UpdateDrawNodeList();
            return new HpTextNode(row, text);
        }

        public void Show(AtkTextNode* name, ReadOnlySpan<byte> value, FontType font, byte size, Vector4? color, int gap, bool isCasting)
        {
            ushort width = 0;
            ushort height = 0;
            name->GetTextDrawSize(&width, &height);
            var x = name->X + (width + gap) * name->ScaleX;
            if (text->X != x || text->Y != name->Y)
                text->SetPositionFloat(x, name->Y);
            if (text->ScaleX != name->ScaleX || text->ScaleY != name->ScaleY)
                text->SetScale(name->ScaleX, name->ScaleY);

            text->EdgeColor = name->EdgeColor;
            text->TextFlags = name->TextFlags & TextFlags.Edge;
            text->TextColor = color is { } rgba
                ? new ByteColor
                {
                    R = ToByte(rgba.X), G = ToByte(rgba.Y), B = ToByte(rgba.Z), A = ToByte(rgba.W),
                }
                : name->TextColor;

            var styleChanged = text->FontType != font || text->FontSize != size;
            if (styleChanged)
            {
                text->SetFont(font);
                text->FontSize = size;
            }
            if (styleChanged || !text->NodeText.AsSpan().SequenceEqual(value))
                text->SetText(value);
            if (!text->IsVisible())
                text->ToggleVisibility(true);

            var castLabel = (AtkTextNode*)castNodes[0];
            if (!isCasting || castLabel == null || castLabel->Type != NodeType.Text)
            {
                SetCastOffset(0f);
                return;
            }

            ushort hpWidth = 0;
            ushort castWidth = 0;
            text->GetTextDrawSize(&hpWidth, &height);
            castLabel->GetTextDrawSize(&castWidth, &height);
            var hpRight = x + hpWidth * text->ScaleX;
            // The native cast label is right aligned inside its node.
            var castLeft = castLabel->X - castOffset + Math.Max(0, castLabel->Width - castWidth) * castLabel->ScaleX;
            SetCastOffset(Math.Max(0f, hpRight + 4f - castLeft));
        }

        public void SetCastOffset(float offset)
        {
            var delta = offset - castOffset;
            if (delta == 0f) return;
            foreach (var node in castNodes)
            {
                if (node != null)
                    node->SetXFloat(node->X + delta);
            }
            castOffset = offset;
        }

        public void Hide()
        {
            SetCastOffset(0f);
            if (text->IsVisible())
                text->ToggleVisibility(false);
        }

        public void Dispose()
        {
            SetCastOffset(0f);
            var node = &text->AtkResNode;
            if (node->PrevSiblingNode != null)
                node->PrevSiblingNode->NextSiblingNode = node->NextSiblingNode;
            node->NextSiblingNode->PrevSiblingNode = node->PrevSiblingNode;
            node->ParentNode->ChildCount--;
            text->Destroy(true);
            row->UldManager.UpdateDrawNodeList();
        }

        private static byte ToByte(float value) => (byte)MathF.Round(Math.Clamp(value, 0f, 1f) * 255);
    }
}
