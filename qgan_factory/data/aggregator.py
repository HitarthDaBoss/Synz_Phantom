import os
import glob
import torch
import numpy as np
import pandas as pd
from sklearn.preprocessing import MinMaxScaler
from .loaders import _map_labels_to_slots

def aggregate_datasets(raw_data_dir="qgan_factory/data/raw", output_path="qgan_factory/data/synz_master_dataset.pt", data_dim=384, label_dim=16):
    """
    Finds all CSV files in raw_data_dir, processes them into the standardized 384-dim
    sequence format with 16-dim AC-WGAN labels, and saves them as a highly compressed
    PyTorch tensor file for fast loading during training.
    """
    csv_files = glob.glob(os.path.join(raw_data_dir, "*.csv"))
    if not csv_files:
        print(f"No CSV files found in {raw_data_dir}. Cannot aggregate.")
        return False
        
    print(f"Found {len(csv_files)} datasets to aggregate.")
    
    all_data = []
    all_labels = []
    
    for file_path in csv_files:
        print(f"Processing: {file_path}")
        try:
            df = pd.read_csv(file_path, low_memory=False)
        except Exception as e:
            print(f"Failed to read {file_path}: {e}")
            continue
            
        # Clean data
        initial_len = len(df)
        df.replace([np.inf, -np.inf], np.nan, inplace=True)
        df.dropna(inplace=True)
        print(f"  Cleaned {initial_len - len(df)} rows with NaN/Inf.")
        
        # Detect label column
        label_col = None
        for candidate in ["Label", "label", "Attack", "attack_cat", "class"]:
            if candidate in df.columns:
                label_col = candidate
                break
                
        if label_col is None:
            print(f"  Skipping {file_path}: No label column found.")
            continue
            
        # Extract features and labels
        feature_df = df.select_dtypes(include=[np.number]).copy()
        if label_col in feature_df.columns:
            feature_df.drop(columns=[label_col], inplace=True)
            
        raw_labels = df[label_col].values
        
        # Homogenize dimensions (Pad/Truncate)
        n_features = feature_df.shape[1]
        if n_features < data_dim:
            padding = pd.DataFrame(
                np.zeros((len(feature_df), data_dim - n_features)),
                columns=[f"pad_{i}" for i in range(data_dim - n_features)],
                index=feature_df.index,
            )
            feature_df = pd.concat([feature_df, padding], axis=1)
        elif n_features > data_dim:
            feature_df = feature_df.iloc[:, :data_dim]
            
        # Scale
        scaler = MinMaxScaler()
        scaled_data = scaler.fit_transform(feature_df).astype(np.float32)
        
        # Map labels
        mapped_labels = _map_labels_to_slots(raw_labels)
        
        all_data.append(torch.from_numpy(scaled_data))
        all_labels.append(torch.from_numpy(mapped_labels))
        print(f"  Successfully processed {len(scaled_data)} samples.")
        
    if not all_data:
        print("Aggregation failed: No valid data extracted.")
        return False
        
    print("Concatenating all datasets...")
    master_data = torch.cat(all_data, dim=0)
    master_labels = torch.cat(all_labels, dim=0)
    
    print(f"Master Dataset Shape: Data={master_data.shape}, Labels={master_labels.shape}")
    
    # Ensure directory exists
    os.makedirs(os.path.dirname(output_path), exist_ok=True)
    
    # Save as .pt file for extremely fast disk loading
    torch.save({
        'data': master_data,
        'labels': master_labels
    }, output_path)
    
    print(f"Master dataset securely saved to {output_path}")
    return True

if __name__ == "__main__":
    import argparse
    parser = argparse.ArgumentParser()
    parser.add_argument('--raw_dir', type=str, default='qgan_factory/data/raw')
    parser.add_argument('--out_file', type=str, default='qgan_factory/data/synz_master_dataset.pt')
    args = parser.parse_args()
    
    aggregate_datasets(args.raw_dir, args.out_file)
