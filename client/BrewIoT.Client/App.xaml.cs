namespace BrewIoT.Client;

public partial class App : Application
{
	readonly ClientSession session;
	public App(ClientSession session)
	{
		this.session = session;
		InitializeComponent();
	}

	protected override Window CreateWindow(IActivationState? activationState)
	{
		return new Window(new ConnectionPage(session, true));
	}
}