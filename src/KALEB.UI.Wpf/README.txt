KALEB.UI.Wpf - Minimal WPF grid & path viewer

After extracting:
1) Add project to solution (if needed):
   dotnet sln add KALEB.UI.Wpf/KALEB.UI.Wpf.csproj

2) Add reference to the pathfinding project:
   dotnet add KALEB.UI.Wpf/KALEB.UI.Wpf.csproj reference KALEB.Pathfinding/KALEB.Pathfinding.csproj

3) Run from Rider (green ▶). Use 'Load JSON...' to pick a workspace file.
   The canvas shows obstacles (red), start (green), goal (blue), cell grid, and the computed path + segment arrows.
