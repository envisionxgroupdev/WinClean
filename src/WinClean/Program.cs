using Velopack;

namespace WinClean;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // O Velopack precisa rodar antes do WPF para gerenciar hooks de instalação,
        // atalhos, desinstalação e reinício automático após atualização.
        VelopackApp.Build().Run();

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
