import os
import zipfile
import sys
import shutil

def authenticate_kaggle():
    try:
        from kaggle.api.kaggle_api_extended import KaggleApi
        api = KaggleApi()
        api.authenticate()
        return api
    except ImportError:
        print("Please run: pip install kaggle")
        sys.exit(1)
    except Exception as e:
        print(f"Kaggle Auth Failed: {e}")
        sys.exit(1)

def download_and_extract(api, dataset_name, download_path):
    os.makedirs(download_path, exist_ok=True)
    print(f"\n[{dataset_name}] Starting download to {download_path}...")
    
    try:
        # Download the dataset using the Kaggle API (automatically unzips if possible, but we use download_dataset to get zip)
        api.dataset_download_files(dataset_name, path=download_path, unzip=True, quiet=False)
        print(f"[{dataset_name}] Download and extraction complete.")
        
        # Cleanup any remaining zip files just in case unzip=False failed somehow or manual zip removal
        for f in os.listdir(download_path):
            if f.endswith(".zip"):
                os.remove(os.path.join(download_path, f))
                
    except Exception as e:
        print(f"\n[ERROR] An unexpected error occurred while processing {dataset_name}: {e}")

if __name__ == "__main__":
    api = authenticate_kaggle()
    
    base_raw_dir = os.path.abspath(os.path.join(os.path.dirname(__file__), "raw"))
    
    datasets = {
        "cicids2017": "pshikk/cicids2017-untampered",
        "cicids2018": "solarmainframe/ids-intrusion-csv",
        "unswnb15": "mrwellsdavid/unsw-nb15"
    }
    
    print("=" * 60)
    print("Synz Phantom - Multi-Dataset Procurement Pipeline")
    print("=" * 60)
    
    for name, kaggle_path in datasets.items():
        target_dir = os.path.join(base_raw_dir, name)
        download_and_extract(api, kaggle_path, target_dir)
        
    print("\n" + "=" * 60)
    print("Procurement Pipeline Complete.")
    print("Awaiting explicit instructions for data augmentation and processing.")
    print("=" * 60)
