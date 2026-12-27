using Avalonia;
using VisualMusic.Core.Graph;

namespace VisualMusic.Desktop.NodeEditor;

internal sealed record NodeSocket(Guid NodeId, NodePort Port, Point Position);
