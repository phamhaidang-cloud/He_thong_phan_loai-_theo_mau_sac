import argparse, json, random
from pathlib import Path
import torch
from torch import nn
from torch.utils.data import DataLoader
from torchvision import datasets, transforms, models

MEAN = [0.485, 0.456, 0.406]
STD = [0.229, 0.224, 0.225]

def main():
    p = argparse.ArgumentParser()
    p.add_argument('--data', default='dataset')
    p.add_argument('--out', default='output')
    p.add_argument('--epochs', type=int, default=15)
    args = p.parse_args()
    if args.epochs < 1: raise ValueError('epochs must be >= 1')
    random.seed(42); torch.manual_seed(42)
    root, out = Path(args.data), Path(args.out)
    out.mkdir(parents=True, exist_ok=True)
    device = torch.device('cuda' if torch.cuda.is_available() else 'cpu')
    normalize = transforms.Normalize(MEAN, STD)
    train_tf = transforms.Compose([transforms.Resize((224,224)),
        transforms.RandomHorizontalFlip(), transforms.RandomRotation(12),
        transforms.ColorJitter(brightness=0.15, contrast=0.12),
        transforms.ToTensor(), normalize])
    eval_tf = transforms.Compose([transforms.Resize((224,224)), transforms.ToTensor(), normalize])
    sets = {k: datasets.ImageFolder(root/k, transform=train_tf if k=='train' else eval_tf)
            for k in ['train','val','test']}
    classes = sets['train'].classes
    if classes != ['blue','red','yellow'] or any(s.classes != classes for s in sets.values()):
        raise ValueError('Each split must contain blue, red, yellow folders with images')
    loaders = {k: DataLoader(s, batch_size=16, shuffle=k=='train', num_workers=0) for k,s in sets.items()}
    model = models.resnet18(weights=models.ResNet18_Weights.DEFAULT)
    model.fc = nn.Linear(model.fc.in_features, 3)
    model.to(device)
    optimizer = torch.optim.AdamW(model.parameters(), lr=1e-4)
    criterion = nn.CrossEntropyLoss()
    best = -1
    for epoch in range(args.epochs):
        model.train(); loss_sum=0; correct=0
        for x,y in loaders['train']:
            x,y=x.to(device),y.to(device)
            optimizer.zero_grad(); z=model(x); loss=criterion(z,y); loss.backward(); optimizer.step()
            loss_sum += loss.item()*len(y); correct += (z.argmax(1)==y).sum().item()
        model.eval(); val_correct=0
        with torch.no_grad():
            for x,y in loaders['val']:
                val_correct += (model(x.to(device)).argmax(1).cpu()==y).sum().item()
        acc=val_correct/len(sets['val'])
        print(f'Epoch {epoch+1}/{args.epochs}: loss={loss_sum/len(sets["train"]):.4f}, train={correct/len(sets["train"]):.3f}, val={acc:.3f}')
        if acc>best:
            best=acc; torch.save(model.state_dict(), out/'resnet18_best.pth')
    model.load_state_dict(torch.load(out/'resnet18_best.pth', map_location=device, weights_only=True))
    model.eval(); cm=torch.zeros((3,3),dtype=torch.int64)
    with torch.no_grad():
        for x,y in loaders['test']:
            for a,b in zip(y, model(x.to(device)).argmax(1).cpu()): cm[a,b]+=1
    print('Classes:', classes, '\nConfusion matrix (rows=true, columns=pred):\n',cm)
    print('Test accuracy:', cm.diag().sum().item()/cm.sum().item())
    model.cpu().eval()
    example=torch.randn(1,3,224,224)
    torch.onnx.export(model, example, str(out/'resnet18_color.onnx'),
        input_names=['input'], output_names=['logits'], opset_version=17, dynamo=False)
    import onnx, onnxruntime as ort, numpy as np
    onnx.checker.check_model(str(out/'resnet18_color.onnx'))
    sess=ort.InferenceSession(str(out/'resnet18_color.onnx'), providers=['CPUExecutionProvider'])
    with torch.no_grad(): expected=model(example).numpy()
    np.testing.assert_allclose(sess.run(None, {'input':example.numpy()})[0], expected, rtol=1e-3, atol=1e-4)
    (out/'labels.txt').write_text('\n'.join(classes)+'\n', encoding='utf-8')
    (out/'metrics.json').write_text(json.dumps({'classes':classes,'confusion_matrix':cm.tolist(),'test_accuracy':cm.diag().sum().item()/cm.sum().item()},indent=2))
    print('Export and ONNX comparison OK:', out)

if __name__=='__main__': main()
