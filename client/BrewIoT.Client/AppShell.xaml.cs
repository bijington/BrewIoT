namespace BrewIoT.Client;

public partial class AppShell : Shell
{
	public AppShell(ClientSession session)
	{
		InitializeComponent();
		Live.Content = new StatusPage(session);
		History.Content = new HistoryPage(session.Connection!.Client, session.CanOperate);
		Devices.IsVisible = RecipesTab.IsVisible = session.CanOperate;
		if (session.CanOperate) Devices.Content = new DevicesPage(session.Connection!.Client);
	}
}
