using Avalonia;
using NanoVideo.Core.Graph;

namespace NanoVideo.Desktop.NodeEditor;

internal sealed record NodeSocket(Guid NodeId, NodePort Port, Point Position);
