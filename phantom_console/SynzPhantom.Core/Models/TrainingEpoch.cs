namespace SynzPhantom.Core.Models;

/// <summary>
/// Represents a single row from training_loss_history.csv.
/// Columns match the CSV writer in qgan_factory/training/wgan_gp.py (line 466-486).
/// </summary>
public record TrainingEpoch(
    int Epoch,
    double DLoss,
    double Wasserstein,
    double DiagnosticReal,
    double DiagnosticFake,
    double NetworkLoss,
    double TotalGLoss
);
