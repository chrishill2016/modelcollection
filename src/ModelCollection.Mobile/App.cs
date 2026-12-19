using ModelCollection.Models;

namespace ModelCollection.Mobile;

public sealed class App(FirebaseOptions firebase) : Application
{
    protected override Window CreateWindow(IActivationState? activationState) =>
        new(new MainPage(firebase)) { Title = "Model Cars" };
}
