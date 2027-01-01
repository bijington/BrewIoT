namespace BrewIoT.Client;

public partial class AppShell : Shell
{
	public AppShell(ClientSession session)
	{
		InitializeComponent();
		Live.Content = new StatusPage(session);
		Devices.IsVisible = RecipesTab.IsVisible = session.CanOperate;
		if (session.CanOperate) Devices.Content = new DevicesPage(session.Connection!.Client);
	}
}
