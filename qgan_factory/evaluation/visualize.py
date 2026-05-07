import pandas as pd
import matplotlib.pyplot as plt
import os
import argparse

def plot_loss(csv_path, output_dir):
    if not os.path.exists(csv_path):
        print(f"Error: {csv_path} not found.")
        return
        
    df = pd.read_csv(csv_path)
    
    fig, axs = plt.subplots(2, 2, figsize=(15, 10))
    
    # Plot Wasserstein Distance
    axs[0, 0].plot(df['epoch'], df['wasserstein'], label='Wasserstein Dist', color='blue')
    axs[0, 0].set_title('Wasserstein Distance')
    axs[0, 0].set_xlabel('Epoch')
    axs[0, 0].legend()
    
    # Plot D_loss vs Total_G_loss
    axs[0, 1].plot(df['epoch'], df['d_loss'], label='Critic Loss', color='red')
    axs[0, 1].plot(df['epoch'], df['total_g_loss'], label='Generator Loss', color='green')
    axs[0, 1].set_title('Critic vs Generator Loss')
    axs[0, 1].set_xlabel('Epoch')
    axs[0, 1].legend()
    
    # Plot Diagnostic Classification Loss
    axs[1, 0].plot(df['epoch'], df['diagnostic_real'], label='Diagnostic Real', color='orange')
    axs[1, 0].plot(df['epoch'], df['diagnostic_fake'], label='Diagnostic Fake', color='purple')
    axs[1, 0].set_title('AC-WGAN Classification Loss')
    axs[1, 0].set_xlabel('Epoch')
    axs[1, 0].legend()
    
    # Plot Network MSE
    axs[1, 1].plot(df['epoch'], df['network_loss'], label='Network MSE', color='brown')
    axs[1, 1].set_title('Network Structure MSE')
    axs[1, 1].set_xlabel('Epoch')
    axs[1, 1].legend()
    
    plt.tight_layout()
    out_file = os.path.join(output_dir, 'training_curves.png')
    plt.savefig(out_file)
    print(f"Saved training curves to {out_file}")

if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument('--csv', type=str, default='results_phantom/training_loss_history.csv')
    parser.add_argument('--out', type=str, default='results_phantom')
    args = parser.parse_args()
    
    os.makedirs(args.out, exist_ok=True)
    plot_loss(args.csv, args.out)
