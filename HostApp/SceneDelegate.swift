import UIKit

final class SceneDelegate: UIResponder, UIWindowSceneDelegate {
    var window: UIWindow?

    func scene(_ scene: UIScene, willConnectTo session: UISceneSession, options connectionOptions: UIScene.ConnectionOptions) {
        guard let windowScene = scene as? UIWindowScene else { return }
        _ = MediaStorage.shared
        let window = UIWindow(windowScene: windowScene)
        let controller = BroadcastViewController()
        window.rootViewController = controller
        self.window = window
        window.makeKeyAndVisible()

        if let url = connectionOptions.urlContexts.first?.url {
            handleImportURL(url, controller: controller)
        }
    }

    func scene(_ scene: UIScene, openURLContexts URLContexts: Set<UIOpenURLContext>) {
        guard let controller = window?.rootViewController as? BroadcastViewController else { return }
        for context in URLContexts { handleImportURL(context.url, controller: controller) }
    }

    private func handleImportURL(_ url: URL, controller: BroadcastViewController) {
        guard url.scheme?.lowercased() == "wdavideo", url.host?.lowercased() == "import" else { return }
        let components = URLComponents(url: url, resolvingAgainstBaseURL: false)
        let jobID = components?.queryItems?.first(where: { $0.name == "job" })?.value
        controller.processMediaImport(jobID: jobID)
    }
}
