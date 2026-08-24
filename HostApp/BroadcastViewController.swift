import ReplayKit
import UIKit

final class BroadcastViewController: UIViewController {
    private let statusLabel = UILabel()
    private let mediaStatusLabel = UILabel()
    private let pickerContainer = UIView()
    private var picker: RPSystemBroadcastPickerView?

    override func viewDidLoad() {
        super.viewDidLoad()
        view.backgroundColor = .systemBackground
        configureUI()
        installBroadcastPicker()
        processMediaImport(jobID: nil)
    }

    func processMediaImport(jobID: String?) {
        mediaStatusLabel.text = jobID.map { "Media job \($0): validating…" } ?? "Checking MediaInbox…"
        MediaImportCoordinator.shared.processPending(jobID: jobID) { [weak self] result in
            DispatchQueue.main.async {
                guard let self else { return }
                switch result.state {
                case .completed:
                    let destination = result.assetLocalIdentifier.map { "Photos asset: \($0)" }
                        ?? result.storedRelativePath.map { "Stored: \($0)" }
                        ?? "Completed"
                    self.mediaStatusLabel.text = "Media job \(result.id): completed\n\(destination)"
                case .failed, .cancelled:
                    self.mediaStatusLabel.text = "Media job \(result.id): \(result.state.rawValue)\n\(result.errorMessage ?? "Unknown error")"
                default:
                    self.mediaStatusLabel.text = "Media job \(result.id): \(result.state.rawValue)"
                }
            }
        }
    }

    private func configureUI() {
        let titleLabel = UILabel()
        titleLabel.text = "WDA Production Agent"
        titleLabel.font = .systemFont(ofSize: 28, weight: .bold)
        titleLabel.textAlignment = .center

        statusLabel.text = "Control: WDA :8100\nH.264 Annex-B TCP: :9200\nTarget: 30 FPS / 4 Mbps"
        statusLabel.font = .monospacedSystemFont(ofSize: 14, weight: .regular)
        statusLabel.numberOfLines = 0
        statusLabel.textAlignment = .center

        mediaStatusLabel.text = "Media: USB Documents transport + PhotoKit importer"
        mediaStatusLabel.font = .monospacedSystemFont(ofSize: 13, weight: .regular)
        mediaStatusLabel.numberOfLines = 0
        mediaStatusLabel.textAlignment = .center
        mediaStatusLabel.textColor = .secondaryLabel

        let hintLabel = UILabel()
        hintLabel.text = "Broadcast video is isolated from WDA control. Media payloads are staged in Documents/MediaInbox over USB and imported on demand."
        hintLabel.font = .systemFont(ofSize: 13)
        hintLabel.textColor = .secondaryLabel
        hintLabel.numberOfLines = 0
        hintLabel.textAlignment = .center

        pickerContainer.translatesAutoresizingMaskIntoConstraints = false
        pickerContainer.backgroundColor = .secondarySystemBackground
        pickerContainer.layer.cornerRadius = 18

        let stack = UIStackView(arrangedSubviews: [titleLabel, statusLabel, mediaStatusLabel, hintLabel, pickerContainer])
        stack.axis = .vertical
        stack.spacing = 18
        stack.alignment = .fill
        stack.translatesAutoresizingMaskIntoConstraints = false
        view.addSubview(stack)

        NSLayoutConstraint.activate([
            stack.leadingAnchor.constraint(equalTo: view.safeAreaLayoutGuide.leadingAnchor, constant: 24),
            stack.trailingAnchor.constraint(equalTo: view.safeAreaLayoutGuide.trailingAnchor, constant: -24),
            stack.centerYAnchor.constraint(equalTo: view.safeAreaLayoutGuide.centerYAnchor),
            pickerContainer.heightAnchor.constraint(equalToConstant: 88)
        ])
    }

    private func installBroadcastPicker() {
        let picker = RPSystemBroadcastPickerView(frame: .zero)
        picker.translatesAutoresizingMaskIntoConstraints = false
        picker.preferredExtension = "com.dztauto.app.broadcast"
        picker.showsMicrophoneButton = false
        pickerContainer.addSubview(picker)
        NSLayoutConstraint.activate([
            picker.widthAnchor.constraint(equalToConstant: 64),
            picker.heightAnchor.constraint(equalToConstant: 64),
            picker.centerXAnchor.constraint(equalTo: pickerContainer.centerXAnchor),
            picker.centerYAnchor.constraint(equalTo: pickerContainer.centerYAnchor)
        ])
        self.picker = picker
    }
}
