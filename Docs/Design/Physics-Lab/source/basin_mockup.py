# SPDX-License-Identifier: AGPL-3.0-or-later
# SPDX-FileCopyrightText: 2026 Bradley Brown
#
# Computes the illustrative basin image used on the Physics Lab design boards
# (magnetic pendulum: bob on a spring over three magnets; k 0.5, c 0.2, h 0.25).
# Semi-implicit Euler, dt 0.015, 3000 steps, 480 x 300 launches; fate = the
# magnet the bob settles near. A design mockup, not an FF render.
# Writes fate.npy / settle.npy; the boards' JPEGs are these coloured with the
# fate palette, shaded by settle time and flipped so y points up.
import numpy as np
from PIL import Image
def run(W=480,H=300,steps=3000,dt=0.015,k=0.5,c=0.2,h=0.25):
    xs=np.linspace(-2.4,2.4,W); ys=np.linspace(-1.5,1.5,H)
    X,Y=np.meshgrid(xs,ys); X=X.astype(np.float64); Y=Y.astype(np.float64)
    VX=np.zeros_like(X); VY=np.zeros_like(X)
    M=np.array([[1,0],[-0.5,0.866],[-0.5,-0.866]])
    settle=np.full(X.shape,steps,dtype=np.int32); fate=np.full(X.shape,-1,dtype=np.int8)
    def acc(X,Y,VX,VY):
        ax=-k*X-c*VX; ay=-k*Y-c*VY
        for mx,my in M:
            dx=mx-X; dy=my-Y; s=(dx*dx+dy*dy+h*h)**-1.5
            ax+=dx*s; ay+=dy*s
        return ax,ay
    for i in range(steps):
        ax,ay=acc(X,Y,VX,VY)
        VX+=ax*dt; VY+=ay*dt; X+=VX*dt; Y+=VY*dt
        if i%20==0:
            sp=VX*VX+VY*VY
            for j,(mx,my) in enumerate(M):
                near=((X-mx)**2+(Y-my)**2<0.01)&(sp<0.01)&(fate<0)
                fate[near]=j; settle[near]=i
    return fate,settle
if __name__=='__main__':
    import sys
    f,s=run()
    np.save('fate.npy',f); np.save('settle.npy',s)
    print((f<0).mean())
