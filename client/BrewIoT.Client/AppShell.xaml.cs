namespace BrewIoT.Client;

public partial class AppShell : Shell
{
	public AppShell(ClientSession session)
	{
		InitializeComponent();
		Live.Content = new StatusPage(session);
		DevicesTab.IsVisible = RecipesTab.IsVisible = session.CanOperate;
	}
}
