using UnityEngine;

// Platform tile from the first part of the lab (prefabs PlatformTile1/2).
public class PlatformTile : MonoBehaviour
{
    public Transform startPoint;     // where this tile connects to the previous one
    public Transform endPoint;       // where the next tile connects
    public GameObject[] obstacles;   // obstacle variants - one is activated at random

    public void ActivateRandomObstacle()
    {
        DeactivateAllObstacles();
        int index = Random.Range(0, obstacles.Length);
        obstacles[index].SetActive(true);
    }

    public void DeactivateAllObstacles()
    {
        foreach (var o in obstacles) o.SetActive(false);
    }
}
