# Code Together for Unity

[Technical Design](DESIGN.md)

![Code Together for Unity](docs/images/banner.webp)

The Unity adapter adds a Code Together panel and drawing tools to the Unity Editor. The current development build supports the shared local display name and favorite color, plus hosting and joining sessions on Windows.

## Install from source

1. Open the included `Code Together Unity Adapter` project in Unity 6.3, or add the package to your own project from its `Packages/com.blueteamgames.code-together/package.json` using **Package Manager > Install package from disk**.
2. In Unity, open **Tools > Blue Team Games > Code Together > Adapter**.
3. For multiplayer, set up [Shared Perspective](https://github.com/KD-Kevin/Shared-Perspective) and open **Connection**. Choose **Locate Shared Perspective** if the setup warning appears. Use **Host Session** or enter a server address and port to join.

Use **Drawing Tools** in the Scene view for guides. Open **User** to set your display name and favorite color. Chat and other multiplayer tools are in development.

[Code Together overview and other adapters](https://github.com/KD-Kevin/code-together)
