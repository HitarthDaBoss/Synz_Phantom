"""
Loss functions for WGAN-GP training.

Ported from QINR-QGAN-Crystal:
  - compute_gradient_penalty() from train_crystal.py
  - Wasserstein loss (no separate function needed — inline in training loop)
"""

import torch
import torch.autograd as autograd


def compute_gradient_penalty(critic, real_samples, fake_samples, labels, device):
    """
    Gradient penalty from Gulrajani et al. (2017).
    Enforces the 1-Lipschitz constraint on the classical critic.
    lambda_gp = 10 is applied at the call site.

    Adapted from train_crystal.py — works on flat concatenated vectors
    (data + labels), same as the crystal version.
    """
    alpha = torch.rand(real_samples.size(0), 1).to(device)
    interpolates = (
        (alpha * real_samples + (1 - alpha) * fake_samples).requires_grad_(True)
    )
    interpolates_cond = torch.cat([interpolates, labels], dim=1)
    d_interpolates = critic(interpolates_cond)

    fake = torch.ones(real_samples.shape[0], 1).to(device).requires_grad_(False)
    gradients = autograd.grad(
        outputs=d_interpolates,
        inputs=interpolates,
        grad_outputs=fake,
        create_graph=True,
        retain_graph=True,
        only_inputs=True,
    )[0]
    gradients = gradients.view(gradients.size(0), -1)
    gradient_penalty = ((gradients.norm(2, dim=1) - 1) ** 2).mean()
    return gradient_penalty
